// The iPhone app's package graph (design, Decision 3): every src/ios/Packages/*/Package.swift
// may depend only on the packages the graph allows, no package but GrimoireEvents itself
// names GrimoireEvents (only the app records usage events), and GRDB is pinned exactly,
// at one version, wherever it is declared, and at that version in the project's committed
// Package.resolved.
import assert from "node:assert/strict";
import { existsSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import path from "node:path";
import { describe, test } from "node:test";
import { fileURLToPath } from "node:url";

const PACKAGES_DIRECTORY = fileURLToPath(new URL("../../src/ios/Packages", import.meta.url));
// The project's Package.resolved, which Xcode builds the app against.
const RESOLVED = fileURLToPath(
  new URL("../../src/ios/Grimoire.xcodeproj/project.xcworkspace/xcshareddata/swiftpm/Package.resolved", import.meta.url),
);
const EVENTS = "GrimoireEvents";
const GRDB = "GRDB";
const GRDB_URL = "https://github.com/groue/GRDB.swift";
const GRDB_PACKAGE = "GRDB.swift";

const GRAPH = {
  GrimoireData: [GRDB],
  GrimoireEvents: [GRDB],
  GrimoireCollection: ["GrimoireData", GRDB],
  GrimoirePortability: ["GrimoireData", "GrimoireCollection", GRDB],
  GrimoireRecognition: [],
};

// The two dependency forms the check reads; any other `.package(` or `.product(` call,
// such as `.package(name:path:)`, `.package(id:from:)`, a nested range call, or a
// product with a condition, is reported rather than skipped.
const PACKAGE_FORM = /^\.package\(\s*(path|url):\s*"([^"]+)"([^()"]*(?:"[^"]*"[^()"]*)*)\)$/;
const PRODUCT_FORM = /^\.product\(\s*name:\s*"([^"]+)"\s*,\s*package:\s*"([^"]+)"\s*\)$/;

// Every `.package(` and `.product(` call in the text, each through its balanced
// closing parenthesis (or to the end of the text when it has none).
function dependencyCalls(text) {
  const calls = [];
  for (const match of text.matchAll(/\.(?:package|product)\(/g)) {
    let depth = 0;
    let index = match.index;
    let inString = false;
    for (; index < text.length; index += 1) {
      const character = text[index];
      if (inString) {
        if (character === "\\") index += 1;
        else if (character === '"') inString = false;
      } else if (character === '"') inString = true;
      else if (character === "(") depth += 1;
      else if (character === ")" && --depth === 0) break;
    }
    calls.push(text.slice(match.index, index + 1));
  }
  return calls;
}

// Answers a list of problems, one line each; empty when the graph holds and the project's
// Package.resolved (at `resolvedPath`) pins GRDB at the manifests' exact version.
function checkPackageGraph(packagesDirectory, resolvedPath) {
  const problems = [];
  const folders = readdirSync(packagesDirectory, { withFileTypes: true })
    .filter((entry) => entry.isDirectory())
    .map((entry) => entry.name)
    .sort();
  for (const folder of folders) {
    if (!Object.hasOwn(GRAPH, folder)) problems.push(`${folder} is not a package in the graph.`);
  }
  const grdbPins = new Map();
  for (const name of Object.keys(GRAPH)) {
    const manifestPath = path.join(packagesDirectory, name, "Package.swift");
    if (!existsSync(manifestPath)) {
      problems.push(`${name} has no Package.swift.`);
      continue;
    }
    const text = readFileSync(manifestPath, "utf8");
    const declared = /Package\(\s*name:\s*"([^"]+)"/.exec(text)?.[1];
    if (declared !== name) problems.push(`${name}/Package.swift declares the package "${declared ?? ""}".`);
    if (name !== EVENTS && text.includes(EVENTS)) problems.push(`${name} names ${EVENTS}; only the app records usage events.`);

    for (const call of dependencyCalls(text)) {
      const packageMatch = PACKAGE_FORM.exec(call);
      const productMatch = PRODUCT_FORM.exec(call);
      if (!packageMatch && !productMatch) {
        problems.push(`${name} has a dependency form the check cannot read: ${call}`);
        continue;
      }
      let dependency;
      if (productMatch) {
        const [, product, owner] = productMatch;
        dependency = product === GRDB && owner === GRDB_PACKAGE ? GRDB : product === owner ? product : `${owner}/${product}`;
      } else {
        const [, kind, location, rest] = packageMatch;
        if (kind === "path") {
          dependency = path.posix.basename(location);
          if (rest.trim() !== "" || location !== `../${dependency}` || !Object.hasOwn(GRAPH, dependency)) dependency = location;
        } else if (location === GRDB_URL) {
          dependency = GRDB;
          const exact = /^\s*,\s*exact:\s*"(\d+\.\d+\.\d+)"\s*$/.exec(rest)?.[1];
          if (!exact || !exact.startsWith("7.")) problems.push(`${name} must pin GRDB with exact: "7.x.y".`);
          else grdbPins.set(name, exact);
        } else {
          dependency = location;
        }
      }
      if (!GRAPH[name].includes(dependency)) problems.push(`${name} names a dependency outside the graph: ${dependency}.`);
    }
  }
  const versions = new Set(grdbPins.values());
  if (versions.size > 1) {
    const listed = [...grdbPins].map(([name, version]) => `${name} ${version}`).join(", ");
    problems.push(`GRDB is pinned at more than one version: ${listed}.`);
  }
  let resolved;
  try {
    resolved = JSON.parse(readFileSync(resolvedPath, "utf8"));
  } catch {
    problems.push("Package.resolved is missing or is not JSON.");
    return problems;
  }
  const pin = (Array.isArray(resolved?.pins) ? resolved.pins : []).find((entry) => entry?.location === GRDB_URL);
  if (!pin) problems.push(`Package.resolved has no pin for ${GRDB_URL}.`);
  else if (versions.size === 1 && pin.state?.version !== [...versions][0]) {
    problems.push(`Package.resolved pins GRDB ${pin.state?.version}, but the manifests pin it exactly at ${[...versions][0]}.`);
  }
  return problems;
}

// A manifest in the shape of the real ones, depending on `dependencies` (graph names).
function manifest(name, dependencies, { grdb = 'exact: "7.12.1"' } = {}) {
  const packages = dependencies.map((dependency) =>
    dependency === GRDB ? `.package(url: "${GRDB_URL}", ${grdb}),` : `.package(path: "../${dependency}"),`,
  );
  const products = dependencies.map((dependency) =>
    dependency === GRDB
      ? `.product(name: "${GRDB}", package: "${GRDB_PACKAGE}"),`
      : `.product(name: "${dependency}", package: "${dependency}"),`,
  );
  return `// swift-tools-version: 6.2
import PackageDescription

let package = Package(
    name: "${name}",
    platforms: [.iOS("27.0"), .macOS("27.0")],
    products: [.library(name: "${name}", targets: ["${name}"])],
    dependencies: [
        ${packages.join("\n        ")}
    ],
    targets: [
        .target(name: "${name}", dependencies: [
            ${products.join("\n            ")}
        ]),
        .testTarget(name: "${name}Tests", dependencies: ["${name}"]),
    ],
    swiftLanguageModes: [.v6]
)
`;
}

// The project's Package.resolved, pinning GRDB at `version`.
function resolvedText(version) {
  const pin = { identity: "grdb.swift", kind: "remoteSourceControl", location: GRDB_URL, state: { revision: "0".repeat(40), version } };
  return `${JSON.stringify({ originHash: "0".repeat(64), pins: [pin], version: 3 }, null, 2)}\n`;
}

// A temporary Packages folder with a valid manifest for each package, changed by `edits`
// (name to manifest text, or null to leave the package out), and the project's
// Package.resolved beside it (`resolved` text, or null for none).
function withPackages(edits, check, { resolved = resolvedText("7.12.1") } = {}) {
  const parent = mkdtempSync(path.join(tmpdir(), "grimoire-package-graph-"));
  const root = path.join(parent, "Packages");
  const resolvedPath = path.join(parent, "Package.resolved");
  mkdirSync(root);
  if (resolved !== null) writeFileSync(resolvedPath, resolved);
  try {
    for (const [name, dependencies] of Object.entries(GRAPH)) {
      const text = Object.hasOwn(edits, name) ? edits[name] : manifest(name, dependencies);
      mkdirSync(path.join(root, name));
      if (text !== null) writeFileSync(path.join(root, name, "Package.swift"), text);
    }
    for (const [name, text] of Object.entries(edits)) {
      if (Object.hasOwn(GRAPH, name)) continue;
      mkdirSync(path.join(root, name));
      writeFileSync(path.join(root, name, "Package.swift"), text);
    }
    check(checkPackageGraph(root, resolvedPath));
  } finally {
    rmSync(parent, { recursive: true, force: true });
  }
}

describe("package graph", () => {
  test("the real manifests hold the graph", () => {
    assert.deepEqual(checkPackageGraph(PACKAGES_DIRECTORY, RESOLVED), []);
  });

  test("valid manifests pass", () => {
    withPackages({}, (problems) => assert.deepEqual(problems, []));
  });

  test("a package other than GrimoireEvents that names GrimoireEvents fails", () => {
    const edits = { GrimoireCollection: manifest("GrimoireCollection", ["GrimoireData", EVENTS, GRDB]) };
    withPackages(edits, (problems) => {
      assert.ok(problems.includes("GrimoireCollection names GrimoireEvents; only the app records usage events."), problems.join("\n"));
    });
  });

  test("a mention of GrimoireEvents anywhere in another manifest fails", () => {
    const edits = { GrimoireRecognition: `${manifest("GrimoireRecognition", [])}// GrimoireEvents\n` };
    withPackages(edits, (problems) => {
      assert.deepEqual(problems, ["GrimoireRecognition names GrimoireEvents; only the app records usage events."]);
    });
  });

  test("a dependency outside the graph fails", () => {
    const edits = { GrimoireData: manifest("GrimoireData", ["GrimoireCollection", GRDB]) };
    withPackages(edits, (problems) => {
      assert.ok(problems.includes("GrimoireData names a dependency outside the graph: GrimoireCollection."), problems.join("\n"));
    });
  });

  test("GRDB in a package the graph keeps free of it fails", () => {
    withPackages({ GrimoireRecognition: manifest("GrimoireRecognition", [GRDB]) }, (problems) => {
      assert.ok(problems.includes("GrimoireRecognition names a dependency outside the graph: GRDB."), problems.join("\n"));
    });
  });

  test("a remote package other than GRDB fails", () => {
    const text = manifest("GrimoireRecognition", []).replace(
      "dependencies: [\n",
      'dependencies: [\n        .package(url: "https://example.com/other.git", exact: "1.0.0"),\n',
    );
    withPackages({ GrimoireRecognition: text }, (problems) => {
      assert.ok(
        problems.includes("GrimoireRecognition names a dependency outside the graph: https://example.com/other.git."),
        problems.join("\n"),
      );
    });
  });

  test("GRDB pinned by a range or at two versions fails", () => {
    withPackages({ GrimoireData: manifest("GrimoireData", [GRDB], { grdb: 'from: "7.12.1"' }) }, (problems) => {
      assert.deepEqual(problems, ['GrimoireData must pin GRDB with exact: "7.x.y".']);
    });
    withPackages({ GrimoireEvents: manifest("GrimoireEvents", [GRDB], { grdb: 'exact: "7.11.0"' }) }, (problems) => {
      assert.equal(problems.length, 1);
      assert.match(problems[0], /^GRDB is pinned at more than one version: /);
    });
  });

  // The check reads only the forms it knows, so every other `.package(` or `.product(`
  // form fails rather than being skipped.
  const unreadForms = [
    [
      "a package declared with name and path",
      "GrimoireCollection",
      (text) => text.replace('.package(path: "../GrimoireData")', '.package(name: "GrimoireData", path: "../GrimoireData")'),
      '.package(name: "GrimoireData", path: "../GrimoireData")',
    ],
    [
      "a registry package",
      "GrimoireData",
      (text) => text.replace(`.package(url: "${GRDB_URL}", exact: "7.12.1")`, '.package(id: "groue.grdb", from: "7.12.1")'),
      '.package(id: "groue.grdb", from: "7.12.1")',
    ],
    [
      "a package with a nested range call",
      "GrimoireEvents",
      (text) => text.replace('exact: "7.12.1")', '.upToNextMajor(from: "7.12.1"))'),
      `.package(url: "${GRDB_URL}", .upToNextMajor(from: "7.12.1"))`,
    ],
    [
      "a product with a condition",
      "GrimoireData",
      (text) =>
        text.replace(
          `.product(name: "${GRDB}", package: "${GRDB_PACKAGE}")`,
          `.product(name: "${GRDB}", package: "${GRDB_PACKAGE}", condition: .when(platforms: [.iOS]))`,
        ),
      `.product(name: "${GRDB}", package: "${GRDB_PACKAGE}", condition: .when(platforms: [.iOS]))`,
    ],
  ];
  for (const [label, name, edit, form] of unreadForms) {
    test(`${label} fails as a form the check cannot read`, () => {
      const text = edit(manifest(name, GRAPH[name]));
      assert.ok(text.includes(form), "the edit applied");
      withPackages({ [name]: text }, (problems) => {
        assert.ok(
          problems.some((problem) => problem.startsWith(`${name} has a dependency form the check cannot read: ${form.slice(0, 9)}`)),
          problems.join("\n") || "no problems",
        );
      });
    });
  }

  test("a project Package.resolved whose GRDB version differs from the pin fails", () => {
    withPackages({}, (problems) => {
      assert.deepEqual(problems, ["Package.resolved pins GRDB 7.11.0, but the manifests pin it exactly at 7.12.1."]);
    }, { resolved: resolvedText("7.11.0") });
  });

  test("a project Package.resolved without a GRDB pin, or missing, fails", () => {
    withPackages({}, (problems) => {
      assert.deepEqual(problems, ["Package.resolved has no pin for https://github.com/groue/GRDB.swift."]);
    }, { resolved: '{ "pins" : [], "version" : 3 }\n' });
    withPackages({}, (problems) => {
      assert.deepEqual(problems, ["Package.resolved is missing or is not JSON."]);
    }, { resolved: null });
  });

  test("a missing manifest, a renamed package, and an extra folder fail", () => {
    const edits = {
      GrimoirePortability: null,
      GrimoireEvents: manifest("GrimoireLog", [GRDB]),
      GrimoireExtra: manifest("GrimoireExtra", []),
    };
    withPackages(edits, (problems) => {
      assert.deepEqual(problems.sort(), [
        "GrimoireEvents/Package.swift declares the package \"GrimoireLog\".",
        "GrimoireExtra is not a package in the graph.",
        "GrimoirePortability has no Package.swift.",
      ]);
    });
  });
});
