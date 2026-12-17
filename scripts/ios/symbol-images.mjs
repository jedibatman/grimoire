// `pnpm ios:symbols`: writes the iPhone app's bundled symbol images (design, Decision 2
// of add-ios-symbol-and-print-images). It reads the seed bundle's symbol and set files,
// downloads each named SVG from Scryfall's SVG host one at a time, checks it, adds a
// 32-point natural size to its root element, and only then writes anything: it stages
// the new folders and the lock beside their targets, swaps the asset catalog's
// `CardSymbols` and `SetIcons` folders in (moving them back on a failure), and renames
// the lock into place last, so a failed run leaves the images and lock as they were. A file whose lock entry has the same source and whose
// committed bytes match the lock is reused without a request; `--force` downloads all.
// `--check` downloads nothing and reports each difference between the seed, the
// committed images, and the lock. Exit codes: 0 written, up to date, or checked clean;
// 1 a failed run or a difference; 2 bad arguments.
import { createHash } from "node:crypto";
import { existsSync, mkdirSync, readdirSync, readFileSync, realpathSync, renameSync, rmdirSync, rmSync, writeFileSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

export const USAGE = "Usage: node scripts/ios/symbol-images.mjs [--check | --force]";
export const RUN_HINT = "Run pnpm ios:symbols to update the committed symbol images and their lock.";
export const UP_TO_DATE = "Symbol images are up to date.";
export const USER_AGENT = "Grimoire-Scripts/1.0";
export const REQUEST_GAP_MS = 100;
export const TIMEOUT_MS = 30_000;
export const MAX_BODY_BYTES = 65_536;
export const NATURAL_SIZE = 32;

const REPOSITORY_ROOT = fileURLToPath(new URL("../..", import.meta.url));
const DEFAULT_SEED = path.join(REPOSITORY_ROOT, "src/catalog-seed/mtg");
const DEFAULT_ASSETS = path.join(REPOSITORY_ROOT, "src/ios/Grimoire/Resources/Symbols.xcassets");
const DEFAULT_LOCK = path.join(REPOSITORY_ROOT, "src/ios/Config/symbol-images.lock.json");
// Each run stages under its own process id; a folder whose process is gone is left over.
const STAGING = path.join(REPOSITORY_ROOT, "src/ios/Build/symbol-images-staging");

const SYMBOLOGY_FILE = "symbology_seed.json";
const SETS_FILE = "sets_seed.json";
const CARD_SYMBOLS = "CardSymbols";
const SET_ICONS = "SetIcons";
const NAMESPACES = [CARD_SYMBOLS, SET_ICONS];
const CONTENTS = "Contents.json";
// Finder's folder metadata is never an image and never a difference.
const IGNORED_NAMES = new Set([".DS_Store"]);

// A seed, download, check, or file problem: exit 1.
export class SymbolImageError extends Error {}

// A problem with the command line: exit 2.
class UsageError extends Error {}

// ── Image names (design, Global Constraints, "Image Names") ─────────────────────────

const CARD_SYMBOL_URL = /^https:\/\/svgs\.scryfall\.io\/card-symbols\/([A-Za-z0-9_-]{1,32})\.svg$/;
const SET_ICON_URL = /^https:\/\/svgs\.scryfall\.io\/sets\/([A-Za-z0-9_-]{1,32})\.svg(?:\?.*)?$/s;

// "CardSymbols/WU" for a card symbol's svg_uri, or null when it fails the rule.
export function cardSymbolImageName(uri) {
  const match = typeof uri === "string" ? CARD_SYMBOL_URL.exec(uri) : null;
  return match ? `${CARD_SYMBOLS}/${match[1]}` : null;
}

// "SetIcons/m10" for a set's icon_svg_uri, or null when it fails the rule.
export function setIconImageName(uri) {
  const match = typeof uri === "string" ? SET_ICON_URL.exec(uri) : null;
  return match ? `${SET_ICONS}/${match[1]}` : null;
}

const byCodePoint = (left, right) => (left < right ? -1 : left > right ? 1 : 0);
const sha256 = (bytes) => createHash("sha256").update(bytes).digest("hex");
const json = (value) => `${JSON.stringify(value, null, 2)}\n`;

// ── The plan the seed names ─────────────────────────────────────────────────────────

function readSeedFile(seedDir, name) {
  const file = path.join(seedDir, name);
  let bytes;
  try {
    bytes = readFileSync(file);
  } catch (problem) {
    throw new SymbolImageError(`Cannot read the seed file ${name}: ${problem.message}`);
  }
  let entries;
  try {
    entries = JSON.parse(bytes.toString("utf8"));
  } catch (problem) {
    throw new SymbolImageError(`The seed file ${name} is not JSON: ${problem.message}`);
  }
  if (!Array.isArray(entries)) throw new SymbolImageError(`The seed file ${name} is not a JSON array.`);
  return { hash: sha256(bytes), entries };
}

// Every image the seed names, sorted by asset, and each URL that fails the image-name
// rule. A set icon shared by several sets takes the first such set's URL by set code.
function planImages(seedDir) {
  const symbology = readSeedFile(seedDir, SYMBOLOGY_FILE);
  const sets = readSeedFile(seedDir, SETS_FILE);
  const images = new Map();
  const problems = [];

  const symbols = symbology.entries
    .map((entry) => ({ key: String(entry?.symbol), uri: entry?.svg_uri }))
    .sort((left, right) => byCodePoint(left.key, right.key));
  for (const { key, uri } of symbols) {
    const asset = cardSymbolImageName(uri);
    if (!asset) {
      problems.push(`The symbol ${key} has an svg_uri that is not https://svgs.scryfall.io/card-symbols/<name>.svg: ${uri}`);
    } else if (!images.has(asset)) {
      images.set(asset, { asset, source: uri, setIcon: false });
    }
  }

  const icons = sets.entries
    .map((entry) => ({ key: String(entry?.code), uri: entry?.icon_svg_uri }))
    .sort((left, right) => byCodePoint(left.key, right.key));
  for (const { key, uri } of icons) {
    const asset = setIconImageName(uri);
    if (!asset) {
      problems.push(`The set ${key} has an icon_svg_uri that is not https://svgs.scryfall.io/sets/<name>.svg: ${uri}`);
    } else if (!images.has(asset)) {
      images.set(asset, { asset, source: uri, setIcon: true });
    }
  }

  return {
    seed: { [SYMBOLOGY_FILE]: symbology.hash, [SETS_FILE]: sets.hash },
    images: [...images.values()].sort((left, right) => byCodePoint(left.asset, right.asset)),
    problems,
  };
}

// ── The asset catalog's files (design, Global Constraints, "Asset Catalog Layout") ──

const ROOT_CONTENTS = json({ info: { author: "xcode", version: 1 } });
const NAMESPACE_CONTENTS = json({ info: { author: "xcode", version: 1 }, properties: { "provides-namespace": true } });

function imageSetContents(stem, template) {
  return json({
    images: [{ filename: `${stem}.svg`, idiom: "universal" }],
    info: { author: "xcode", version: 1 },
    properties: { "preserves-vector-representation": true, "template-rendering-intent": template ? "template" : "original" },
  });
}

// Set symbols are always template images; a card symbol is one when it is single dark.
const isTemplate = (setIcon, sized) => setIcon || isSingleDark(sized);

function splitAsset(asset) {
  const [namespace, stem] = asset.split("/");
  return { namespace, stem };
}

const imageSetFolder = (asset) => {
  const { namespace, stem } = splitAsset(asset);
  return `${namespace}/${stem}.imageset`;
};
const svgPath = (asset) => `${imageSetFolder(asset)}/${splitAsset(asset).stem}.svg`;

// ── Card symbol colours (design, Global Constraints, "Card Symbol Colours") ─────────

// A fill or stroke attribute's value, or a fill or stroke declaration in a style
// attribute or a <style> element. `fill-rule` and `fill-opacity` are not colours.
const PAINT = /\b(?:fill|stroke)(?:[ \t\r\n]*=[ \t\r\n]*(?:"([^"]*)"|'([^']*)')|[ \t\r\n]*:([^;"'}<>]*))/gi;
const HEX_COLOR = /^#(?:([0-9a-f])([0-9a-f])([0-9a-f])|([0-9a-f]{2})([0-9a-f]{2})([0-9a-f]{2}))$/;
export const DARK_LUMINANCE = 0.2;

// WCAG's relative luminance of a `#rgb`, `#rrggbb`, or `black` colour; null for any other.
function relativeLuminance(color) {
  const match = HEX_COLOR.exec(color === "black" ? "#000" : color);
  if (!match) return null;
  const channels = match[1] !== undefined ? match.slice(1, 4).map((digit) => digit + digit) : match.slice(4, 7);
  const [red, green, blue] = channels.map((hex) => {
    const value = Number.parseInt(hex, 16) / 255;
    return value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4;
  });
  return 0.2126 * red + 0.7152 * green + 0.0722 * blue;
}

// Whether a card symbol is drawn only in dark colours: it names at least one fill or
// stroke colour other than `none`, and each is one this rule reads with a relative
// luminance below 0.2. Such a symbol is a template image that the app tints.
export function isSingleDark(body) {
  const text = Buffer.isBuffer(body) ? body.toString("utf8") : body;
  let colors = 0;
  for (const match of text.matchAll(PAINT)) {
    const color = (match[1] ?? match[2] ?? match[3]).replace(/!important/i, "").trim().toLowerCase();
    if (color === "none") continue;
    const luminance = relativeLuminance(color);
    if (luminance === null || luminance >= DARK_LUMINANCE) return false;
    colors += 1;
  }
  return colors > 0;
}

// ── SVG checks and natural size (design, Global Constraints) ───────────────────────

// Matched against the lower-cased body after numeric character references are decoded.
const FORBIDDEN = [
  ["<script", /<script/],
  ["<foreignObject", /<foreignobject/],
  ["<image", /<image/],
  ["<feImage", /<feimage/],
  ["<use", /<use/],
  ["@import", /@import/],
  ["an href attribute", /\bhref\s*=/],
  ["a url( that is not a local #reference", /url\((?!['"]?#)/],
  ["an on… event attribute", /(?:^|[\s"'/])on[a-z]+\s*=/],
  ["a prefixed element", /<[a-z_][\w.-]*:/],
  ["a backslash", /\\/],
  ["image-set(", /image-set\(/],
  ["<animate", /<animate/],
  ["<set", /<set/],
];
const CHARACTER_REFERENCE = /&#(?:x([0-9a-f]+)|([0-9]+));/gi;

function decodeCharacterReferences(text) {
  return text.replace(CHARACTER_REFERENCE, (reference, hex, decimal) => {
    const code = hex !== undefined ? Number.parseInt(hex, 16) : Number.parseInt(decimal, 10);
    return code <= 0x10ffff ? String.fromCodePoint(code) : reference;
  });
}
const ROOT_START = /^[ \t\r\n]*(?:<\?xml[\s\S]*?\?>[ \t\r\n]*)?<svg(?=[ \t\r\n/>])/;
const ATTRIBUTE = /([^\s=/>]+)[ \t\r\n]*=[ \t\r\n]*(?:"([^"]*)"|'([^']*)')/g;
const NUMBER = /^[+-]?(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?$/;

// "32", "17.143": rounded to 3 decimals without trailing zeros or a trailing point.
export function formatLength(value) {
  const fixed = value.toFixed(3);
  return fixed.replace(/0+$/, "").replace(/\.$/, "");
}

// The served body with ` width="W" height="H"` inserted after `<svg`, or an Error
// naming the check it fails.
export function sizeSvg(body) {
  if (body.length > MAX_BODY_BYTES) return new Error(`is ${body.length} bytes, over ${MAX_BODY_BYTES}`);
  let text;
  try {
    text = new TextDecoder("utf-8", { fatal: true, ignoreBOM: true }).decode(body);
  } catch {
    return new Error("is not UTF-8");
  }
  const start = ROOT_START.exec(text);
  if (!start) return new Error("does not start with an <svg> element");
  const scanned = decodeCharacterReferences(text).toLowerCase();
  const forbidden = FORBIDDEN.find(([, pattern]) => pattern.test(scanned));
  if (forbidden) return new Error(`contains ${forbidden[0]}`);

  const tagStart = start[0].length;
  let tagEnd = tagStart;
  let quote = null;
  for (; tagEnd < text.length; tagEnd += 1) {
    const character = text[tagEnd];
    if (quote) {
      if (character === quote) quote = null;
    } else if (character === '"' || character === "'") {
      quote = character;
    } else if (character === ">") {
      break;
    }
  }
  if (tagEnd >= text.length) return new Error("has an unclosed <svg> start tag");
  const attributes = new Map();
  for (const match of text.slice(tagStart, tagEnd).matchAll(ATTRIBUTE)) {
    attributes.set(match[1], match[2] ?? match[3]);
  }
  if (!attributes.has("viewBox")) return new Error("has no viewBox on its <svg> element");
  if (attributes.has("width") || attributes.has("height")) return new Error("already has a width or height on its <svg> element");
  const parts = attributes.get("viewBox").trim().split(/[ \t\r\n,]+/);
  if (parts.length !== 4 || !parts.every((part) => NUMBER.test(part))) {
    return new Error(`has a viewBox that is not four numbers: ${attributes.get("viewBox")}`);
  }
  const [width, height] = parts.slice(2).map(Number);
  if (!(width > 0 && height > 0 && Number.isFinite(width) && Number.isFinite(height))) {
    return new Error(`has a viewBox without a positive width and height: ${attributes.get("viewBox")}`);
  }
  const longest = Math.max(width, height);
  const size = ` width="${formatLength((NATURAL_SIZE * width) / longest)}" height="${formatLength((NATURAL_SIZE * height) / longest)}"`;
  return Buffer.from(text.slice(0, tagStart) + size + text.slice(tagStart), "utf8");
}

// The body as served: the committed bytes without the ` width="…" height="…"` that
// sizeSvg inserted right after `<svg`; null when the file does not start that way.
const INSERTED_SIZE = / width="[^"]*" height="[^"]*"/y;
function unsizeSvg(bytes) {
  const text = bytes.toString("utf8");
  const start = ROOT_START.exec(text);
  if (!start) return null;
  INSERTED_SIZE.lastIndex = start[0].length;
  if (!INSERTED_SIZE.exec(text)) return null;
  return Buffer.from(text.slice(0, start[0].length) + text.slice(INSERTED_SIZE.lastIndex), "utf8");
}

// ── The lock (design, Global Constraints, "Lock File") ──────────────────────────────

function lockText(seed, entries) {
  return json({
    version: 1,
    seed: { [SYMBOLOGY_FILE]: seed[SYMBOLOGY_FILE], [SETS_FILE]: seed[SETS_FILE] },
    images: entries.map(({ asset, source, source_sha256, sha256: hash, bytes }) => ({ asset, source, source_sha256, sha256: hash, bytes })),
  });
}

function readLock(lockPath) {
  if (!existsSync(lockPath)) return null;
  const text = readFileSync(lockPath, "utf8");
  let lock;
  try {
    lock = JSON.parse(text);
  } catch (problem) {
    throw new SymbolImageError(`The lock ${path.basename(lockPath)} is not JSON: ${problem.message}`);
  }
  if (lock?.version !== 1 || !Array.isArray(lock.images) || typeof lock.seed !== "object" || lock.seed === null) {
    throw new SymbolImageError(`The lock ${path.basename(lockPath)} is not a version 1 symbol image lock.`);
  }
  return { text, lock };
}

function readIfFile(file) {
  try {
    return readFileSync(file);
  } catch {
    return null;
  }
}

// ── Writing ─────────────────────────────────────────────────────────────────────────

const defaultSleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

async function download(image, fetch) {
  const fail = (reason) => new SymbolImageError(`${image.asset} (${image.source}) ${reason}`);
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(new DOMException("The request timed out.", "TimeoutError")), TIMEOUT_MS);
  try {
    const response = await fetch(image.source, {
      headers: { "User-Agent": USER_AGENT, Accept: "image/svg+xml" },
      redirect: "error",
      signal: controller.signal,
    });
    if (response.redirected) throw fail("was redirected");
    if (response.status < 200 || response.status > 299) throw fail(`answered HTTP ${response.status}`);
    // Read no further than one byte past the cap.
    const chunks = [];
    let total = 0;
    const reader = response.body?.getReader();
    while (reader) {
      const { done, value } = await reader.read();
      if (done) break;
      total += value.length;
      if (total > MAX_BODY_BYTES) {
        await reader.cancel();
        throw fail(`is over ${MAX_BODY_BYTES} bytes`);
      }
      chunks.push(value);
    }
    return Buffer.concat(chunks);
  } catch (problem) {
    if (problem instanceof SymbolImageError) throw problem;
    const reason = problem?.name === "TimeoutError" ? `timed out after ${TIMEOUT_MS / 1000} seconds` : problem?.message ?? String(problem);
    throw fail(`could not be downloaded: ${reason}`);
  } finally {
    clearTimeout(timer);
  }
}

// Every file the asset folder should hold, by path relative to it, with its bytes.
function assetFiles(images) {
  const files = new Map([[CONTENTS, Buffer.from(ROOT_CONTENTS)]]);
  for (const namespace of NAMESPACES) files.set(`${namespace}/${CONTENTS}`, Buffer.from(NAMESPACE_CONTENTS));
  for (const image of images) {
    const { stem } = splitAsset(image.asset);
    files.set(svgPath(image.asset), image.sized);
    files.set(`${imageSetFolder(image.asset)}/${CONTENTS}`, Buffer.from(imageSetContents(stem, isTemplate(image.setIcon, image.sized))));
  }
  return files;
}

// Every file under a folder, by relative path; an empty map when it does not exist.
function listFiles(directory) {
  const files = new Map();
  (function walk(current, prefix) {
    if (!existsSync(current)) return;
    for (const entry of readdirSync(current, { withFileTypes: true })) {
      if (IGNORED_NAMES.has(entry.name)) continue;
      const relative = prefix ? `${prefix}/${entry.name}` : entry.name;
      if (entry.isDirectory()) walk(path.join(current, entry.name), relative);
      else files.set(relative, path.join(current, entry.name));
    }
  })(directory, "");
  return files;
}

function matchesDisk(assetDir, lockPath, files, lock) {
  const onDisk = listFiles(assetDir);
  if (onDisk.size !== files.size) return false;
  for (const [relative, bytes] of files) {
    const file = onDisk.get(relative);
    if (!file || !bytes.equals(readFileSync(file))) return false;
  }
  const committedLock = readIfFile(lockPath);
  return committedLock !== null && committedLock.toString("utf8") === lock;
}

function writeFiles(root, files) {
  for (const [relative, bytes] of files) {
    const file = path.join(root, relative);
    mkdirSync(path.dirname(file), { recursive: true });
    writeFileSync(file, bytes);
  }
}

function processIsGone(pid) {
  try {
    process.kill(pid, 0);
    return false;
  } catch (error) {
    return error.code === "ESRCH";
  }
}

// Removes the staging folders of runs that were interrupted: those whose process is no
// longer running. A running run's folder is left alone.
function removeAbandonedStaging(stagingDir) {
  if (!existsSync(stagingDir)) return;
  for (const name of readdirSync(stagingDir)) {
    const pid = /^\d+$/.test(name) ? Number(name) : null;
    if (pid !== null && pid !== process.pid && processIsGone(pid)) rmSync(path.join(stagingDir, name), { recursive: true, force: true });
  }
}

// What the asset catalog's root holds besides Contents.json, CardSymbols, and SetIcons.
// A run moves only those three, so anything else would stay and differ on every run.
function strayRootItems(assetDir) {
  if (!existsSync(assetDir)) return [];
  const expected = new Set([CONTENTS, ...NAMESPACES]);
  return readdirSync(assetDir)
    .filter((name) => !expected.has(name) && !IGNORED_NAMES.has(name))
    .sort(byCodePoint);
}

// Moves the staged namespace folders and root Contents.json into place, moving the old
// ones into the staging folder first; on any failure it moves back what it moved.
function replaceFolders(assetDir, staged, retired) {
  const moved = [];
  try {
    mkdirSync(assetDir, { recursive: true });
    for (const name of [...NAMESPACES, CONTENTS]) {
      const target = path.join(assetDir, name);
      if (existsSync(target)) {
        renameSync(target, path.join(retired, name));
        moved.push({ from: path.join(retired, name), to: target });
      }
      renameSync(path.join(staged, name), target);
      moved.push({ from: target, to: path.join(staged, name) });
    }
  } catch (problem) {
    const unrestored = [];
    for (const { from, to } of moved.reverse()) {
      try {
        renameSync(from, to);
      } catch {
        unrestored.push(to);
      }
    }
    const suffix = unrestored.length
      ? ` Could not move back ${unrestored.join(", ")}; restore the folder with git restore.`
      : "";
    throw new SymbolImageError(`Could not replace the symbol images: ${problem.message}.${suffix}`);
  }
}

// Downloads, checks, and sizes every image the seed names, then replaces the committed
// images and lock, staging under `stagingDir` (on the same volume as `assetDir`). Answers
// what it did.
export async function writeSymbolImages({
  seedDir,
  assetDir,
  lockPath,
  fetch = globalThis.fetch,
  sleep = defaultSleep,
  force = false,
  stagingDir = STAGING,
}) {
  const plan = planImages(seedDir);
  if (plan.problems.length) throw new SymbolImageError(plan.problems.join("\n"));
  const stray = strayRootItems(assetDir);
  if (stray.length) {
    throw new SymbolImageError(
      `The asset catalog ${path.basename(assetDir)} holds ${stray.join(", ")} beside ${CONTENTS}, ${NAMESPACES.join(", and ")}; remove ${stray.length === 1 ? "it" : "them"} and run again.`,
    );
  }
  const committed = readLock(lockPath);
  const locked = new Map((committed?.lock.images ?? []).map((entry) => [entry.asset, entry]));

  let downloaded = 0;
  let reused = 0;
  const images = [];
  for (const image of plan.images) {
    const entry = locked.get(image.asset);
    if (!force && entry && entry.source === image.source) {
      const current = readIfFile(path.join(assetDir, svgPath(image.asset)));
      if (current && sha256(current) === entry.sha256) {
        images.push({ ...image, sized: current, source_sha256: entry.source_sha256 });
        reused += 1;
        continue;
      }
    }
    if (downloaded > 0) await sleep(REQUEST_GAP_MS);
    downloaded += 1;
    const body = await download(image, fetch);
    const sized = sizeSvg(body);
    if (sized instanceof Error) throw new SymbolImageError(`${image.asset} (${image.source}) ${sized.message}`);
    images.push({ ...image, sized, source_sha256: sha256(body) });
  }

  const entries = images.map((image) => ({ ...image, sha256: sha256(image.sized), bytes: image.sized.length }));
  const lock = lockText(plan.seed, entries);
  const files = assetFiles(images);
  const summary = {
    changed: false,
    downloaded,
    reused,
    cardSymbols: images.filter((image) => !image.setIcon).length,
    setIcons: images.filter((image) => image.setIcon).length,
    bytes: entries.reduce((total, entry) => total + entry.bytes, 0),
  };
  if (matchesDisk(assetDir, lockPath, files, lock)) return summary;

  removeAbandonedStaging(stagingDir);
  const staging = path.join(stagingDir, String(process.pid));
  rmSync(staging, { recursive: true, force: true });
  const staged = path.join(staging, "new");
  const retired = path.join(staging, "old");
  const partialLock = `${lockPath}.partial`;
  try {
    mkdirSync(retired, { recursive: true });
    writeFiles(staged, files);
    mkdirSync(path.dirname(lockPath), { recursive: true });
    writeFileSync(partialLock, lock);
    replaceFolders(assetDir, staged, retired);
    renameSync(partialLock, lockPath);
  } finally {
    rmSync(partialLock, { force: true });
    rmSync(staging, { recursive: true, force: true });
    try {
      rmdirSync(stagingDir);
    } catch {
      // Another run's staging folder is still there.
    }
  }
  return { ...summary, changed: true };
}

// ── Checking ────────────────────────────────────────────────────────────────────────

// Each difference between the seed, the committed images, and the lock, as one line
// naming what differs; empty when they agree. Downloads nothing.
export function checkSymbolImages({ seedDir, assetDir, lockPath }) {
  const plan = planImages(seedDir);
  const problems = [...plan.problems];
  let committed;
  try {
    committed = readLock(lockPath);
  } catch (problem) {
    return [...problems, problem.message];
  }
  if (!committed) return [...problems, `The lock ${path.basename(lockPath)} is missing.`];
  const { lock, text } = committed;

  for (const name of [SYMBOLOGY_FILE, SETS_FILE]) {
    if (lock.seed[name] !== plan.seed[name]) problems.push(`The seed file ${name} changed since the lock was written.`);
  }
  const assets = new Set();
  for (const entry of lock.images) {
    if (assets.has(entry?.asset)) problems.push(`${entry.asset} appears more than once in the lock.`);
    assets.add(entry?.asset);
  }
  const sorted = [...lock.images].sort((left, right) => byCodePoint(String(left?.asset), String(right?.asset)));
  if (lockText(lock.seed, sorted) !== text) {
    problems.push(`The lock ${path.basename(lockPath)} is not in the script's format, with its images sorted by asset.`);
  }

  const locked = new Map(lock.images.map((entry) => [entry.asset, entry]));
  const named = new Map(plan.images.map((image) => [image.asset, image]));
  const onDisk = listFiles(assetDir);
  const expected = new Map([
    [CONTENTS, ROOT_CONTENTS],
    ...NAMESPACES.map((namespace) => [`${namespace}/${CONTENTS}`, NAMESPACE_CONTENTS]),
  ]);

  for (const image of plan.images) {
    const entry = locked.get(image.asset);
    const svg = svgPath(image.asset);
    const contentsPath = `${imageSetFolder(image.asset)}/${CONTENTS}`;
    // The image set's Contents.json is compared once its SVG is read; without one, only
    // the missing SVG is reported.
    expected.set(contentsPath, null);
    expected.set(svg, null);
    if (!entry) {
      problems.push(`${image.asset} is missing from the lock.`);
    } else if (entry.source !== image.source) {
      problems.push(`${image.asset} has source ${entry.source} in the lock but ${image.source} in the seed.`);
    }
    const file = onDisk.get(svg);
    if (!file) {
      problems.push(`${image.asset} is missing from the asset catalog.`);
      continue;
    }
    if (!onDisk.has(`${imageSetFolder(image.asset)}/${CONTENTS}`)) {
      problems.push(`${image.asset} has no ${CONTENTS} in its image set.`);
    }
    const bytes = readFileSync(file);
    expected.set(contentsPath, imageSetContents(splitAsset(image.asset).stem, isTemplate(image.setIcon, bytes)));
    if (entry && (sha256(bytes) !== entry.sha256 || bytes.length !== entry.bytes)) {
      problems.push(`${image.asset} has bytes that differ from the lock.`);
    } else if (entry) {
      // The committed bytes match the lock; they must also be the served file, as its
      // source_sha256 records it, passed through the checks and sized as a run would.
      const served = unsizeSvg(bytes);
      if (!served) {
        problems.push(`${image.asset} does not have the natural size the script adds right after <svg.`);
      } else {
        const sized = sizeSvg(served);
        if (sized instanceof Error) problems.push(`${image.asset} ${sized.message}.`);
        else if (!sized.equals(bytes)) problems.push(`${image.asset} is not its served file with the script's natural size.`);
        if (sha256(served) !== entry.source_sha256) {
          problems.push(`${image.asset} without its natural size does not match the lock's source_sha256.`);
        }
      }
    }
  }
  for (const entry of lock.images) {
    if (!named.has(entry.asset)) problems.push(`${entry.asset} is in the lock but the seed does not name it.`);
  }

  const extraImages = new Set();
  for (const [relative, file] of onDisk) {
    if (!expected.has(relative)) {
      const match = /^([^/]+)\/([^/]+)\.imageset\//.exec(relative);
      if (match && NAMESPACES.includes(match[1]) && !named.has(`${match[1]}/${match[2]}`)) {
        extraImages.add(`${match[1]}/${match[2]}`);
      } else {
        problems.push(`${relative} is an extra file in the asset catalog.`);
      }
      continue;
    }
    const contents = expected.get(relative);
    if (contents !== null && readFileSync(file, "utf8") !== contents) problems.push(`${relative} differs from the asset catalog layout.`);
  }
  for (const asset of extraImages) problems.push(`${asset} is in the asset catalog but the seed does not name it.`);
  // A stray root item that holds no file (an empty folder) is not in the file walk above,
  // but it still fails a run, so the check reports it too.
  for (const name of strayRootItems(assetDir)) {
    const holdsFile = [...onDisk.keys()].some((relative) => relative === name || relative.startsWith(`${name}/`));
    if (!holdsFile) problems.push(`${name} is a stray item in the asset catalog's root.`);
  }
  for (const relative of expected.keys()) {
    if (!relative.includes(".imageset/") && !onDisk.has(relative)) problems.push(`${relative} is missing from the asset catalog.`);
  }
  return problems;
}

// ── Command line ────────────────────────────────────────────────────────────────────

export function parseArguments(argv) {
  const options = { check: false, force: false };
  for (const argument of argv) {
    if (argument === "--check") options.check = true;
    else if (argument === "--force") options.force = true;
    else throw new UsageError(`Unknown argument: ${argument}`);
  }
  if (options.check && options.force) throw new UsageError("--check and --force cannot be used together.");
  return options;
}

export async function main(argv, { out = (line) => console.log(line), error = (line) => console.error(line) } = {}) {
  let options;
  try {
    options = parseArguments(argv);
  } catch (problem) {
    if (!(problem instanceof UsageError)) throw problem;
    error(problem.message);
    error(USAGE);
    return 2;
  }
  const paths = { seedDir: DEFAULT_SEED, assetDir: DEFAULT_ASSETS, lockPath: DEFAULT_LOCK };
  try {
    if (options.check) {
      const problems = checkSymbolImages(paths);
      if (!problems.length) {
        out(UP_TO_DATE);
        return 0;
      }
      for (const problem of problems) error(problem);
      error(RUN_HINT);
      return 1;
    }
    const started = performance.now();
    const summary = await writeSymbolImages({ ...paths, force: options.force });
    const seconds = ((performance.now() - started) / 1000).toFixed(1);
    if (!summary.changed) {
      out(UP_TO_DATE);
    } else {
      out(
        `Wrote ${summary.cardSymbols + summary.setIcons} symbol images (${summary.cardSymbols} card symbols, ${summary.setIcons} set symbols), ` +
          `${summary.bytes} bytes: ${summary.downloaded} downloaded, ${summary.reused} reused, in ${seconds} s.`,
      );
    }
    return 0;
  } catch (problem) {
    error(problem instanceof SymbolImageError ? problem.message : `Could not write the symbol images: ${problem?.message ?? problem}`);
    return 1;
  }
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
  process.exitCode = await main(process.argv.slice(2));
}
