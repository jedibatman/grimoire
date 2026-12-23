// The web's palette and foundation tokens, generated into the iPhone app's colour sets and
// Swift constants (design, Decision 10 and Interfaces, "Design Tokens"). The generator runs
// against a copy of the repository's files in a scratch folder, so no case touches the
// committed tree except the drift check, which only reads it.
import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { cpSync, mkdirSync, mkdtempSync, readdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import path from "node:path";
import { after, describe, test } from "node:test";
import { fileURLToPath } from "node:url";

import {
  COLOUR_SET_DIRECTORY,
  STYLES_FILE,
  SWIFT_FILE,
  generate,
  parseColour,
  points,
  runDesignTokens,
} from "./design-tokens.mjs";

const SCRIPT = fileURLToPath(new URL("./design-tokens.mjs", import.meta.url));
const REPOSITORY_ROOT = fileURLToPath(new URL("../..", import.meta.url));
const STYLES = readFileSync(path.join(REPOSITORY_ROOT, STYLES_FILE), "utf8");

// The identifiers of Interfaces, "Design Tokens".
const PALETTE = [
  "bg", "surface", "surfaceRaised", "surfaceSunken",
  "border", "controlBorder",
  "text", "textStrong", "muted",
  "accent", "accentStrong", "onAccent", "link", "linkHover", "focus",
  "danger", "dangerText", "success", "successText", "warning", "warningText", "info",
  "setBadgeBg", "setBadgeText", "rarityUncommon", "rarityRare", "rarityMythic", "brandMarkBorder", "shadow", "backdrop",
];
const SCANNER = ["scanBoxTracking", "scanBoxReady"];
const CONSTANTS = {
  Spacing: { hair: 2, xxs: 4, xs: 6, sm: 8, md: 12, lg: 16, xl: 20, xxl: 24, section: 32, sectionLg: 40 },
  Padding: { panel: 16, overlay: 20, hero: 24, page: 40 },
  Radius: { xs: 6, sm: 7, md: 9, lg: 12, card: 14 },
  Size: { stripeWidth: 5, focusWidth: 3, controlHeight: 44, bottomBarHeight: 56 },
};

const scratch = mkdtempSync(path.join(tmpdir(), "grimoire-design-tokens-test-"));
after(() => rmSync(scratch, { recursive: true, force: true }));
let roots = 0;

// A scratch repository root holding `styles.css` (the real one unless given), plus the
// generated files when `generated` is true.
function scratchRoot({ styles = STYLES, generated = false } = {}) {
  roots += 1;
  const root = path.join(scratch, `root-${roots}`);
  mkdirSync(path.dirname(path.join(root, STYLES_FILE)), { recursive: true });
  writeFileSync(path.join(root, STYLES_FILE), styles);
  if (generated) {
    const out = path.join(root, COLOUR_SET_DIRECTORY);
    mkdirSync(path.dirname(out), { recursive: true });
    cpSync(path.join(REPOSITORY_ROOT, COLOUR_SET_DIRECTORY), out, { recursive: true });
    mkdirSync(path.dirname(path.join(root, SWIFT_FILE)), { recursive: true });
    cpSync(path.join(REPOSITORY_ROOT, SWIFT_FILE), path.join(root, SWIFT_FILE));
  }
  return root;
}

function run(root, ...args) {
  const lines = [];
  const status = runDesignTokens(args, { root, report: (line) => lines.push(line) });
  return { status, output: lines.join("\n") };
}

const colourSet = (files, name) => JSON.parse(files.get(`${COLOUR_SET_DIRECTORY}/${name}.colorset/Contents.json`));
const anyAndDark = (set) => {
  const any = set.colors.find((entry) => !entry.appearances);
  const dark = set.colors.find((entry) => entry.appearances?.some((item) => item.appearance === "luminosity" && item.value === "dark"));
  return { any: any?.color, dark: dark?.color };
};
const hex = (color) => {
  const { red, green, blue } = color.components;
  return `#${[red, green, blue].map((part) => part.slice(2)).join("").toLowerCase()}`;
};
const cssValue = (block, name) => {
  const start = STYLES.indexOf(block);
  const body = STYLES.slice(start, STYLES.indexOf("}", start));
  return new RegExp(`--${name}:\\s*([^;]+);`).exec(body)[1].trim();
};

describe("colour sets", () => {
  const files = generate(STYLES);
  const kebab = (name) => name.replace(/[A-Z]/g, (letter) => `-${letter.toLowerCase()}`);

  test("every light and dark palette token becomes a colour set with its Any and Dark values", () => {
    for (const name of PALETTE) {
      const { any, dark } = anyAndDark(colourSet(files, name));
      assert.ok(any && dark, `${name} has Any and Dark entries`);
      for (const [color, block] of [[any, "/* palette: light */"], [dark, "/* palette: dark */"]]) {
        const value = cssValue(block, kebab(name));
        if (value.startsWith("#")) {
          assert.equal(hex(color), value, `${name} in ${block}`);
          assert.equal(color.components.alpha, "1.000");
        } else {
          const [, red, green, blue, percent] = /^rgb\((\d+) (\d+) (\d+) \/ (\d+)%\)$/.exec(value);
          const expected = `#${[red, green, blue].map((part) => Number(part).toString(16).padStart(2, "0")).join("")}`;
          assert.equal(hex(color), expected, `${name} in ${block}`);
          assert.equal(color.components.alpha, (Number(percent) / 100).toFixed(3), `${name} alpha in ${block}`);
        }
        assert.equal(color["color-space"], "srgb");
      }
    }
  });

  test("the two scanner tokens take the dark palette's text and accent in both appearances", () => {
    for (const [name, source] of [["scanBoxTracking", "text"], ["scanBoxReady", "accent"]]) {
      const { any, dark } = anyAndDark(colourSet(files, name));
      assert.equal(hex(any), cssValue("/* palette: dark */", source));
      assert.deepEqual(any, dark);
    }
  });

  test("no other colour set is written, and the folder provides the Grimoire namespace", () => {
    const sets = [...files.keys()]
      .filter((file) => file.endsWith(".colorset/Contents.json"))
      .map((file) => file.slice(COLOUR_SET_DIRECTORY.length + 1, -".colorset/Contents.json".length))
      .sort();
    assert.deepEqual(sets, [...PALETTE, ...SCANNER].sort());
    const folder = JSON.parse(files.get(`${COLOUR_SET_DIRECTORY}/Contents.json`));
    assert.equal(folder.properties["provides-namespace"], true);
  });

  test("an rgb() value keeps its alpha, as a three-decimal string, with upper-case hex components", () => {
    assert.equal(cssValue("/* palette: light */", "shadow"), "rgb(40 30 10 / 14%)");
    const { any, dark } = anyAndDark(colourSet(files, "shadow"));
    assert.deepEqual(any.components, { alpha: "0.140", blue: "0x0A", green: "0x1E", red: "0x28" });
    assert.deepEqual(dark.components, { alpha: "0.250", blue: "0x00", green: "0x00", red: "0x00" });
    assert.deepEqual(parseColour("#f7F4ee"), { red: 0xf7, green: 0xf4, blue: 0xee, alpha: 1 });
  });

  test("a fractional percentage alpha rounds halves up to three decimals", () => {
    assert.equal(parseColour("rgb(40 30 10 / 14.25%)").alpha, 0.143);
    assert.equal(parseColour("rgb(40 30 10 / 14.24%)").alpha, 0.142);
    const styles = STYLES.replace("--shadow: rgb(40 30 10 / 14%);", "--shadow: rgb(40 30 10 / 14.25%);");
    const { any } = anyAndDark(colourSet(generate(styles), "shadow"));
    assert.equal(any.components.alpha, "0.143");
  });

  test("the files are byte-stable", () => {
    const again = generate(STYLES);
    assert.deepEqual([...again.entries()], [...files.entries()]);
  });
});

describe("unsupported colour forms", () => {
  for (const value of ["#fff", "hsl(0 0% 100%)", "rgb(40, 30, 10)", "rgb(40 30 10 / 0.14)", "rgb(300 30 10 / 14%)", "white", "#f7f4eezz"]) {
    test(`${value} fails the parser`, () => {
      assert.throws(() => parseColour(value), /Unsupported colour/);
    });
  }

  test("a run on styles holding one exits 2 and writes nothing", () => {
    const root = scratchRoot({ styles: STYLES.replace("--bg: #f7f4ee;", "--bg: hsl(40 40% 95%);") });
    const result = run(root);
    assert.equal(result.status, 2);
    assert.match(result.output, /--bg/);
    assert.throws(() => readdirSync(path.join(root, COLOUR_SET_DIRECTORY)), { code: "ENOENT" });
  });

  test("a light token missing from the dark block exits 2", () => {
    const start = STYLES.indexOf("/* palette: dark */");
    const styles = STYLES.slice(0, start) + STYLES.slice(start).replace("  --info: #8db8f0;\n", "");
    assert.equal(run(scratchRoot({ styles })).status, 2);
  });
});

describe("foundation constants", () => {
  test("rem values become points rounded halves up, so 0.45rem is 7 and 0.3rem is 5", () => {
    assert.equal(points("0.45rem"), 7);
    assert.equal(points("0.3rem"), 5);
    assert.equal(points("0.35rem"), 6);
    assert.equal(points("0.15625rem"), 3);
    assert.equal(points("0.2rem"), 3);
    assert.equal(points("2.75rem"), 44);
  });

  test("a clamp() value takes its first bound, so clamp(1rem, 3vw, 1.5rem) is 16", () => {
    assert.equal(points("clamp(1rem, 3vw, 1.5rem)"), 16);
    assert.equal(points("clamp(2.5rem, 8vw, 6rem)"), 40);
  });

  test("a px value is taken as points, and other units fail", () => {
    assert.equal(points("12px"), 12);
    assert.throws(() => points("3vw"), /Unsupported length/);
    assert.throws(() => points("1em"), /Unsupported length/);
  });

  const swift = generate(STYLES).get(SWIFT_FILE);

  test("--radius-pill produces no constant", () => {
    assert.doesNotMatch(swift, /let pill\b/);
    assert.doesNotMatch(swift, /999/);
  });

  test("the Swift identifiers and values equal the design's", () => {
    for (const [type, constants] of Object.entries(CONSTANTS)) {
      const body = new RegExp(`enum ${type} \\{\\n([\\s\\S]*?)\\n\\}`).exec(swift)?.[1];
      assert.ok(body, `enum ${type}`);
      const found = Object.fromEntries([...body.matchAll(/static let (\w+): CGFloat = (\d+)/g)].map((m) => [m[1], Number(m[2])]));
      assert.deepEqual(found, constants, type);
    }
    assert.match(swift, /static let overlay = Elevation\(y: 20, radius: 28\)/);
    assert.match(swift, /static let popover = Elevation\(y: 12, radius: 16\)/);
    assert.match(swift, /enum Motion \{\n {4}static let fast: Animation = \.easeOut\(duration: 0\.15\)\n\}/);
    assert.match(swift, /extension Color \{\n {4}static let grimoire = GrimoirePalette\(\)\n\}/);
    const palette = [...swift.matchAll(/^ {4}let (\w+) = Color\("Grimoire\/(\w+)"\)$/gm)];
    assert.deepEqual(palette.map((m) => m[1]), [...PALETTE, ...SCANNER]);
    assert.ok(palette.every((m) => m[1] === m[2]));
  });
});

describe("the --check option", () => {
  test("passes on the committed files", () => {
    const result = spawnSync(process.execPath, [SCRIPT, "--check"], { encoding: "utf8" });
    assert.equal(result.status, 0, result.stderr);
  });

  test("passes on a fresh write, which a second write leaves unchanged", () => {
    const root = scratchRoot();
    assert.equal(run(root).status, 0);
    assert.equal(run(root, "--check").status, 0);
  });

  test("fails on an edited copy of a colour set and names it", () => {
    const root = scratchRoot({ generated: true });
    const file = path.join(root, COLOUR_SET_DIRECTORY, "bg.colorset", "Contents.json");
    writeFileSync(file, readFileSync(file, "utf8").replace('"0xF7"', '"0xF6"'));
    const result = run(root, "--check");
    assert.equal(result.status, 1);
    assert.match(result.output, /bg\.colorset/);
  });

  test("fails on an edited copy of the Swift file and names it", () => {
    const root = scratchRoot({ generated: true });
    const file = path.join(root, SWIFT_FILE);
    writeFileSync(file, readFileSync(file, "utf8").replace("hair: CGFloat = 2", "hair: CGFloat = 3"));
    const result = run(root, "--check");
    assert.equal(result.status, 1);
    assert.match(result.output, /DesignTokens\.generated\.swift/);
  });

  test("fails when a palette value changes and the files are not regenerated", () => {
    const root = scratchRoot({ styles: STYLES.replace("--accent: #85560f;", "--accent: #85560e;"), generated: true });
    const result = run(root, "--check");
    assert.equal(result.status, 1);
    assert.match(result.output, /accent\.colorset/);
  });

  test("fails on a colour set the styles no longer name, which a write removes", () => {
    const root = scratchRoot({ generated: true });
    cpSync(path.join(root, COLOUR_SET_DIRECTORY, "bg.colorset"), path.join(root, COLOUR_SET_DIRECTORY, "old.colorset"), { recursive: true });
    const result = run(root, "--check");
    assert.equal(result.status, 1);
    assert.match(result.output, /old\.colorset/);
    assert.equal(run(root).status, 0);
    assert.equal(run(root, "--check").status, 0);
  });

  test("an unknown argument exits 2", () => {
    assert.equal(run(scratchRoot(), "--fix").status, 2);
  });
});
