// `node scripts/ios/design-tokens.mjs [--check]`: generates the iPhone app's colour sets and
// Swift design constants from the web's palette and foundations blocks in
// src/frontend/src/app/styles.css (design, Decision 10), so the two apps keep one source.
//
// - Palette: every token of the "palette: light" and "palette: dark" blocks becomes the
//   colour set Grimoire/<camelName> with Any (light) and Dark values, plus scanBoxTracking
//   (the dark --text) and scanBoxReady (the dark --accent) with one value in both. Only
//   #rrggbb and rgb(r g b / a%) are read.
// - Foundations: --space-*, --pad-*, --radius-* (not --radius-pill: pills use Capsule()),
//   the stripe and focus widths, the control and bottom bar heights, and the elevations
//   become CGFloat points: rem × 16 rounded halves up, a clamp()'s first bound, px as
//   points. An elevation is a y offset and half its blur. --duration-fast and
//   --ease-standard become Motion.fast.
//
// Without --check it writes the files. With --check it writes nothing and exits 1 when any
// committed file differs from what it would write. Exit 2 on a parse or usage error.
import { mkdirSync, readFileSync, readdirSync, realpathSync, rmSync, writeFileSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

export const STYLES_FILE = "src/frontend/src/app/styles.css";
export const COLOUR_SET_DIRECTORY = "src/ios/Grimoire/Resources/Assets.xcassets/Grimoire";
export const SWIFT_FILE = "src/ios/Grimoire/Design/DesignTokens.generated.swift";

const REPOSITORY_ROOT = fileURLToPath(new URL("../..", import.meta.url));
const LIGHT_BLOCK = "/* palette: light */";
const DARK_BLOCK = "/* palette: dark */";
const FOUNDATIONS_BLOCK = "/* foundations */";
const SCANNER_TOKENS = [
  ["scanBoxTracking", "text"],
  ["scanBoxReady", "accent"],
];
const SIZE_TOKENS = ["stripe-width", "focus-width", "control-height", "bottom-bar-height"];
const NOT_GENERATED = new Set(["radius-pill"]);
const EASINGS = { "ease-out": "easeOut", "ease-in": "easeIn", "ease-in-out": "easeInOut", linear: "linear" };
const REM_POINTS = 16;

class ParseError extends Error {}

const camel = (name) => name.replace(/-([a-z0-9])/g, (_, letter) => letter.toUpperCase());

// Rounds to the nearest whole number, halves up, ignoring binary noise below a millionth.
const roundHalfUp = (value) => Math.floor(Math.round(value * 1e6) / 1e6 + 0.5);

// The custom properties of the block that follows `marker`, in source order, as [name, value].
function block(css, marker) {
  const start = css.indexOf(marker);
  if (start < 0) throw new ParseError(`styles.css has no ${marker} block.`);
  const open = css.indexOf("{", start);
  const close = css.indexOf("}", open);
  if (open < 0 || close < 0) throw new ParseError(`styles.css has no braces after ${marker}.`);
  const body = css.slice(open + 1, close);
  return [...body.matchAll(/--([a-z0-9-]+)\s*:\s*([^;]+);/g)].map((match) => [match[1], match[2].trim()]);
}

// { red, green, blue, alpha } of a #rrggbb or rgb(r g b / a%) value; channels 0-255, alpha 0-1
// rounded halves up to three decimals (14.25% is 0.143).
export function parseColour(value) {
  const hexMatch = /^#([0-9a-fA-F]{2})([0-9a-fA-F]{2})([0-9a-fA-F]{2})$/.exec(value);
  if (hexMatch) {
    const [red, green, blue] = hexMatch.slice(1).map((part) => Number.parseInt(part, 16));
    return { red, green, blue, alpha: 1 };
  }
  const rgbMatch = /^rgb\((\d{1,3}) (\d{1,3}) (\d{1,3}) \/ (\d{1,3}(?:\.\d+)?)%\)$/.exec(value);
  if (rgbMatch) {
    const [red, green, blue] = rgbMatch.slice(1, 4).map(Number);
    const percent = Number(rgbMatch[4]);
    if ([red, green, blue].every((channel) => channel <= 255) && percent <= 100) {
      return { red, green, blue, alpha: roundHalfUp(percent * 10) / 1000 };
    }
  }
  throw new ParseError(`Unsupported colour "${value}": only #rrggbb and rgb(r g b / a%) are read.`);
}

// Whole points for a rem, px, or clamp() length (a clamp takes its first bound).
export function points(value) {
  const clamp = /^clamp\(\s*([^,]+),/.exec(value);
  const length = clamp ? clamp[1].trim() : value;
  const match = /^(\d+(?:\.\d+)?)(rem|px)$/.exec(length);
  if (!match) throw new ParseError(`Unsupported length "${value}": only rem, px, and clamp() of them are read.`);
  const number = Number(match[1]);
  return roundHalfUp(match[2] === "rem" ? number * REM_POINTS : number);
}

// The length of a CSS length in unrounded points, for an elevation's blur.
function rawPoints(length) {
  if (length === "0") return 0;
  const match = /^(\d+(?:\.\d+)?)(rem|px)$/.exec(length);
  if (!match) throw new ParseError(`Unsupported length "${length}": only rem and px are read.`);
  return Number(match[1]) * (match[2] === "rem" ? REM_POINTS : 1);
}

function elevation(name, value) {
  const match = /^(\S+) (\S+) (\S+) var\(--shadow\)$/.exec(value);
  if (!match || rawPoints(match[1]) !== 0) {
    throw new ParseError(`Unsupported elevation --${name} "${value}": expected "0 <y> <blur> var(--shadow)".`);
  }
  return { y: points(match[2]), radius: roundHalfUp(rawPoints(match[3]) / 2) };
}

function motion(foundations) {
  const duration = /^(\d+(?:\.\d+)?)(ms|s)$/.exec(foundations.get("duration-fast") ?? "");
  const easing = EASINGS[foundations.get("ease-standard")];
  if (!duration || !easing) {
    throw new ParseError("--duration-fast must be a ms or s time and --ease-standard one of " + Object.keys(EASINGS).join(", ") + ".");
  }
  const seconds = Number(duration[1]) / (duration[2] === "ms" ? 1000 : 1);
  return { easing, seconds: String(Number(seconds.toFixed(6))) };
}

function foundationPoints(name, value) {
  try {
    return points(value);
  } catch (error) {
    throw new ParseError(`foundations --${name}: ${error.message}`);
  }
}

function readTokens(css) {
  const light = new Map(block(css, LIGHT_BLOCK));
  const dark = new Map(block(css, DARK_BLOCK));
  const foundations = new Map(block(css, FOUNDATIONS_BLOCK));
  const lightNames = [...light.keys()].join(" ");
  const darkNames = [...dark.keys()].join(" ");
  if (lightNames !== darkNames) {
    throw new ParseError(`The light and dark palette blocks name different tokens:\n  light: ${lightNames}\n  dark:  ${darkNames}`);
  }
  if (light.size === 0) throw new ParseError("The light palette block holds no tokens.");

  const colour = (blockName, name, value) => {
    try {
      return parseColour(value);
    } catch (error) {
      throw new ParseError(`${blockName} --${name}: ${error.message}`);
    }
  };
  const colours = [...light].map(([name, value]) => ({
    name: camel(name),
    any: colour("palette: light", name, value),
    dark: colour("palette: dark", name, dark.get(name)),
  }));
  for (const [name, source] of SCANNER_TOKENS) {
    if (!dark.has(source)) throw new ParseError(`The dark palette has no --${source} for ${name}.`);
    const value = colour("palette: dark", source, dark.get(source));
    colours.push({ name, any: value, dark: value });
  }

  const groups = { Spacing: [], Padding: [], Radius: [], Size: [] };
  const elevations = [];
  for (const [name, value] of foundations) {
    if (NOT_GENERATED.has(name)) continue;
    const prefixed = /^(space|pad|radius|elevation)-(.+)$/.exec(name);
    if (prefixed?.[1] === "space") groups.Spacing.push([camel(prefixed[2]), foundationPoints(name, value)]);
    else if (prefixed?.[1] === "pad") groups.Padding.push([camel(prefixed[2]), foundationPoints(name, value)]);
    else if (prefixed?.[1] === "radius") groups.Radius.push([camel(prefixed[2]), foundationPoints(name, value)]);
    else if (prefixed?.[1] === "elevation") elevations.push([camel(prefixed[2]), elevation(name, value)]);
  }
  for (const name of SIZE_TOKENS) {
    if (!foundations.has(name)) throw new ParseError(`The foundations block has no --${name}.`);
    groups.Size.push([camel(name), foundationPoints(name, foundations.get(name))]);
  }
  return { colours, groups, elevations, motion: motion(foundations) };
}

const component = (channel) => `0x${channel.toString(16).toUpperCase().padStart(2, "0")}`;

// Xcode's asset catalog JSON layout: two-space indent and " : " between key and value.
function xcodeJson(value, indent = "") {
  const inner = `${indent}  `;
  if (Array.isArray(value)) {
    return `[\n${value.map((item) => inner + xcodeJson(item, inner)).join(",\n")}\n${indent}]`;
  }
  if (value && typeof value === "object") {
    const entries = Object.entries(value).map(([key, item]) => `${inner}${JSON.stringify(key)} : ${xcodeJson(item, inner)}`);
    return `{\n${entries.join(",\n")}\n${indent}}`;
  }
  return JSON.stringify(value);
}

const INFO = { author: "xcode", version: 1 };

function colourSet({ any, dark }) {
  const color = ({ red, green, blue, alpha }) => ({
    "color-space": "srgb",
    components: { alpha: alpha.toFixed(3), blue: component(blue), green: component(green), red: component(red) },
  });
  return `${xcodeJson({
    colors: [
      { color: color(any), idiom: "universal" },
      { appearances: [{ appearance: "luminosity", value: "dark" }], color: color(dark), idiom: "universal" },
    ],
    info: INFO,
  })}\n`;
}

function swiftFile({ colours, groups, elevations, motion: fast }) {
  const lines = [
    "// Generated by scripts/ios/design-tokens.mjs from src/frontend/src/app/styles.css; do not edit.",
    "// Run `node scripts/ios/design-tokens.mjs` after a palette or foundations change. Colour",
    "// values live in Assets.xcassets/Grimoire/*.colorset; type is in Typography.swift.",
    "import SwiftUI",
    "",
    "extension Color {",
    "    static let grimoire = GrimoirePalette()",
    "}",
    "",
    "/// The web's palette as asset-catalog colours, light and dark. scanBoxTracking and",
    "/// scanBoxReady have the same value in both appearances, for the always-dark scanner.",
    "struct GrimoirePalette: Sendable {",
    ...colours.map(({ name }) => `    let ${name} = Color("Grimoire/${name}")`),
    "}",
  ];
  const comments = {
    Spacing: "/// The web's --space-* tokens, in points.",
    Padding: "/// The web's --pad-* tokens: the first (minimum) bound of each clamp(), in points.",
    Radius: "/// The web's --radius-* tokens, in points. Pills use Capsule().",
    Size: "/// The web's stripe and focus widths and control and bottom bar heights, in points.",
  };
  for (const [type, constants] of Object.entries(groups)) {
    lines.push("", comments[type], `enum ${type} {`);
    for (const [name, value] of constants) lines.push(`    static let ${name}: CGFloat = ${value}`);
    lines.push("}");
  }
  lines.push(
    "",
    "/// The web's --elevation-* shadows: a y offset and half the CSS blur as the radius, drawn",
    "/// in Color.grimoire.shadow.",
    "struct Elevation: Sendable {",
    "    let y: CGFloat",
    "    let radius: CGFloat",
    "",
    ...elevations.map(([name, { y, radius }]) => `    static let ${name} = Elevation(y: ${y}, radius: ${radius})`),
    "}",
    "",
    "/// The web's --duration-fast with --ease-standard.",
    "enum Motion {",
    `    static let fast: Animation = .${fast.easing}(duration: ${fast.seconds})`,
    "}",
  );
  return `${lines.join("\n")}\n`;
}

// Every generated file, as a Map from its repository-relative path to its text.
export function generate(css) {
  const tokens = readTokens(css);
  const files = new Map();
  files.set(`${COLOUR_SET_DIRECTORY}/Contents.json`, `${xcodeJson({ info: INFO, properties: { "provides-namespace": true } })}\n`);
  for (const colour of tokens.colours) {
    files.set(`${COLOUR_SET_DIRECTORY}/${colour.name}.colorset/Contents.json`, colourSet(colour));
  }
  files.set(SWIFT_FILE, swiftFile(tokens));
  return files;
}

const readOrNull = (file) => {
  try {
    return readFileSync(file, "utf8");
  } catch (error) {
    if (error.code === "ENOENT") return null;
    throw error;
  }
};

// Colour set folders under the Grimoire folder that the generator would not write.
function staleColourSets(root, files) {
  let entries;
  try {
    entries = readdirSync(path.join(root, COLOUR_SET_DIRECTORY), { withFileTypes: true });
  } catch (error) {
    if (error.code === "ENOENT") return [];
    throw error;
  }
  return entries
    .filter((entry) => entry.isDirectory() && entry.name.endsWith(".colorset"))
    .map((entry) => `${COLOUR_SET_DIRECTORY}/${entry.name}`)
    .filter((folder) => !files.has(`${folder}/Contents.json`))
    .sort();
}

// Runs the generator against the repository at `root`; answers the exit code.
export function runDesignTokens(args, { root = REPOSITORY_ROOT, report = (line) => console.error(line) } = {}) {
  const check = args.includes("--check");
  const unknown = args.filter((arg) => arg !== "--check");
  if (unknown.length > 0) {
    report(`Unknown argument ${unknown[0]}. Usage: node scripts/ios/design-tokens.mjs [--check]`);
    return 2;
  }
  let files;
  try {
    files = generate(readFileSync(path.join(root, STYLES_FILE), "utf8"));
  } catch (error) {
    if (!(error instanceof ParseError) && error.code !== "ENOENT") throw error;
    report(error.message);
    return 2;
  }
  const stale = staleColourSets(root, files);
  const changed = [...files].filter(([file, text]) => readOrNull(path.join(root, file)) !== text).map(([file]) => file);
  if (check) {
    if (changed.length === 0 && stale.length === 0) return 0;
    report("Design tokens are out of date. Run node scripts/ios/design-tokens.mjs.");
    for (const file of changed) report(`  differs: ${file}`);
    for (const folder of stale) report(`  not generated: ${folder}`);
    return 1;
  }
  for (const folder of stale) rmSync(path.join(root, folder), { recursive: true, force: true });
  for (const file of changed) {
    mkdirSync(path.dirname(path.join(root, file)), { recursive: true });
    writeFileSync(path.join(root, file), files.get(file));
  }
  return 0;
}

function invokedDirectly() {
  if (!process.argv[1]) return false;
  try {
    return realpathSync(process.argv[1]) === realpathSync(fileURLToPath(import.meta.url));
  } catch {
    return false;
  }
}

if (invokedDirectly()) {
  process.exitCode = runDesignTokens(process.argv.slice(2));
}
