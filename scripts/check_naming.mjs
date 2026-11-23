// Offline repository naming scan. Every term, form, allowance, path list, and
// exemption lives in scripts/naming/terms.json, so this source spells none of them.
// It reads tracked and non-ignored untracked files from `git ls-files` and reports
// each hit as `path:line:column`. Line 0 is the file's path itself; columns count
// UTF-16 code units, as JavaScript strings do. Exit codes: 0 clean, 1 hits or expired
// exemptions, 2 the scan could not run.
import { lstatSync, readFileSync, realpathSync } from "node:fs";
import path from "node:path";
import { spawnSync } from "node:child_process";
import { fileURLToPath } from "node:url";

export const TERMS_FILE = fileURLToPath(new URL("./naming/terms.json", import.meta.url));

const ALNUM = "A-Za-z0-9";
const IDENT = "A-Za-z0-9_";

// ---------------------------------------------------------------------------
// Configuration

export function globToRegExp(glob) {
  let source = "";
  for (let index = 0; index < glob.length; index += 1) {
    const char = glob[index];
    if (char === "*" && glob[index + 1] === "*") {
      if (glob[index + 2] === "/") {
        source += "(?:.*/)?";
        index += 2;
      } else {
        source += ".*";
        index += 1;
      }
    } else if (char === "*") {
      source += "[^/]*";
    } else if (char === "?") {
      source += "[^/]";
    } else {
      source += char.replace(/[.+^${}()|[\]\\]/g, "\\$&");
    }
  }
  return new RegExp(`^${source}$`);
}

function matcher(globs = []) {
  const patterns = globs.map(globToRegExp);
  return (file) => patterns.some((pattern) => pattern.test(file));
}

export function loadTerms(file = TERMS_FILE) {
  return compileTerms(JSON.parse(readFileSync(file, "utf8")));
}

export function compileTerms(config) {
  const forms = config.nameForms;
  const words = forms.words.map(escape).join("|");
  const followers = new Set(forms.followers.map((word) => word.toLowerCase()));
  return {
    config,
    include: matcher(config.scan.include),
    exclude: matcher(config.scan.exclude),
    pathOnly: matcher(config.scan.pathOnly),
    dataExtensions: new Set(config.scan.dataExtensions),
    scannedDataFiles: new Set(config.scan.scannedDataFiles),
    headingOnly: matcher(config.scan.headingOnly.paths),
    headingOnlyExcept: matcher(config.scan.headingOnly.except),
    suffixes: config.termSuffixes ?? [],
    terms: config.terms.map((entry) => ({
      term: entry.term,
      spaced: Boolean(entry.spaced),
      forms: entry.forms.map((form) => form.map((word) => word.toLowerCase())),
    })),
    nameWords: new Set(forms.words),
    followers,
    mtgNouns: new Set(forms.mtgNouns.map((word) => word.toLowerCase())),
    phrase: new RegExp(
      `(?<![${IDENT}])(?:${forms.articles.map(escape).join("|")})\\s+(${words})(?![${IDENT}])`,
      "g",
    ),
    followed: new RegExp(
      `(?<![${IDENT}])(${words})(?:(?=(\\s+|-)([${ALNUM}]+)(?![${IDENT}]))|(${forms.possessives.map(escape).join("|")})(?![${IDENT}]))`,
      "g",
    ),
    wordInMatch: new RegExp(`(?<![${ALNUM}])(?:${words})(?![a-z])`),
    listed: forms.listed.map((entry) => ({ name: entry.name, pattern: new RegExp(entry.pattern, "g") })),
    allow: config.allow.map((entry) => ({
      pattern: allowPattern(entry),
      applies: entry.paths ? matcher(entry.paths) : () => true,
    })),
    formatPatterns: config.formatNames.patterns.map((pattern) => new RegExp(pattern, "g")),
    formatFile: matcher(config.formatNames.paths),
    rulesPath: matcher(config.rulesPaths.paths),
    exemptions: config.exemptions.map((entry) => ({ ...entry, covers: matcher(entry.paths) })),
  };
}

/**
 * An allow entry is a raw `pattern`, or identifier `names` that also stay allowed
 * as a segment of a longer identifier (`useEventTarget`, `isCurrentTarget`).
 */
function allowPattern(entry) {
  if (entry.pattern) return new RegExp(entry.pattern, "g");
  const alternatives = entry.names.flatMap((name) => {
    const capital = name[0].toUpperCase() + name.slice(1);
    const segment = `(?<![A-Z])${escape(capital)}(?![a-z])`;
    return name === capital ? [segment] : [`(?<![${ALNUM}])${escape(name)}(?![a-z])`, segment];
  });
  return new RegExp(alternatives.join("|"), "g");
}

/** True when `lower` is `word` or its plural (`s`, `es`, or `y` to `ies`). */
function inflectionOf(lower, word, suffixes) {
  if (lower === word || suffixes.some((suffix) => lower === word + suffix)) return true;
  return word.endsWith("y") && lower === `${word.slice(0, -1)}ies`;
}

function inflectedIn(lower, words, suffixes) {
  if (words.has(lower)) return true;
  if (suffixes.some((suffix) => lower.endsWith(suffix) && words.has(lower.slice(0, -suffix.length)))) return true;
  return lower.endsWith("ies") && words.has(`${lower.slice(0, -3)}y`);
}

function escape(text) {
  return text.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
}

// ---------------------------------------------------------------------------
// Scope

/** Returns "skip", "path" (path only), "full", or "heading" (path and first heading only). */
export function scanMode(file, terms) {
  if (!terms.include(file) || terms.exclude(file)) return "skip";
  if (terms.pathOnly(file)) return "path";
  const base = path.posix.basename(file);
  if (!terms.scannedDataFiles.has(base)) {
    const extension = path.posix.extname(base).toLowerCase();
    if (terms.dataExtensions.has(extension)) return "path";
  }
  if (terms.headingOnly(file) && !terms.headingOnlyExcept(file)) return "heading";
  return "full";
}

export function exemptionFor(file, terms, activeChanges) {
  return terms.exemptions.find((entry) => activeChanges.has(entry.change) && entry.covers(file)) ?? null;
}

export function activeChangesFrom(files) {
  const active = new Set();
  for (const file of files) {
    const match = /^openspec\/changes\/([^/]+)\//.exec(file);
    if (match && match[1] !== "archive") active.add(match[1]);
  }
  return active;
}

/** Exemptions whose owning change is no longer under openspec/changes/. */
export function staleExemptions(terms, files) {
  const active = activeChangesFrom(files);
  const archived = new Map();
  for (const file of files) {
    const match = /^openspec\/changes\/archive\/(\d{4}-\d{2}-\d{2}-([^/]+))\//.exec(file);
    if (match) archived.set(match[2], match[1]);
  }
  return terms.exemptions
    .filter((entry) => !active.has(entry.change))
    .map((entry) => ({
      change: entry.change,
      reason: archived.has(entry.change)
        ? `archived as openspec/changes/archive/${archived.get(entry.change)}`
        : "no longer under openspec/changes/",
    }));
}

// ---------------------------------------------------------------------------
// Matching

function mask(line, pattern) {
  pattern.lastIndex = 0;
  return line.replace(pattern, (match) => " ".repeat(match.length));
}

/** Splits text into words at separators, case changes, and digit runs. */
export function splitWords(text) {
  const words = [];
  for (const run of text.matchAll(/[A-Za-z0-9]+/g)) {
    for (const part of run[0].matchAll(/[A-Z]+(?![a-z])|[A-Z]?[a-z]+|[0-9]+/g)) {
      const start = run.index + part.index;
      words.push({ text: part[0], start, end: start + part[0].length });
    }
  }
  return words;
}

function gapAllowed(gap, spaced) {
  if (gap === "") return true;
  if (/^[_-]+$/.test(gap)) return true;
  return spaced && /^\s+$/.test(gap);
}

function wordMatches(text, word, last, suffixes) {
  const lower = text.toLowerCase();
  return last ? inflectionOf(lower, word, suffixes) : lower === word;
}

function termHits(line, terms) {
  const words = splitWords(line);
  const hits = [];
  for (let index = 0; index < words.length; index += 1) {
    for (const entry of terms.terms) {
      const found = entry.forms.some((form) => {
        if (index + form.length > words.length) return false;
        return form.every((word, offset) => {
          const current = words[index + offset];
          if (!wordMatches(current.text, word, offset === form.length - 1, terms.suffixes)) return false;
          if (offset === 0) return true;
          return gapAllowed(line.slice(words[index + offset - 1].end, current.start), entry.spaced);
        });
      });
      if (found) {
        hits.push({ column: words[index].start + 1, term: entry.term, rule: "banned term" });
        break;
      }
    }
  }
  return hits;
}

function nameFormHits(line, terms) {
  const hits = [];
  for (const run of line.matchAll(new RegExp(`[${IDENT}]+`, "g"))) {
    const parts = splitWords(run[0]).filter((word) => /[A-Za-z]/.test(word.text));
    const named = parts.find((word) => terms.nameWords.has(word.text));
    if (parts.length >= 2 && named) {
      hits.push({ column: run.index + named.start + 1, term: run[0], rule: "compound identifier" });
    }
  }
  // Listed names come before phrases so a shared column reports the listed name.
  for (const entry of terms.listed) {
    for (const match of line.matchAll(entry.pattern)) {
      const word = terms.wordInMatch.exec(match[0]);
      const column = match.index + (word ? word.index : 0) + 1;
      hits.push({ column, term: match[0], rule: `listed name (${entry.name})` });
    }
  }
  for (const match of line.matchAll(terms.phrase)) {
    const next = /^\s+([A-Za-z0-9]+)(?![A-Za-z0-9_])/.exec(line.slice(match.index + match[0].length));
    if (next && inflectedIn(next[1].toLowerCase(), terms.mtgNouns, terms.suffixes)) continue;
    const column = match.index + match[0].length - match[1].length + 1;
    hits.push({ column, term: match[0].replace(/\s+/g, " "), rule: "phrase" });
  }
  for (const match of line.matchAll(terms.followed)) {
    const follower = match[3]?.toLowerCase();
    if (follower !== undefined) {
      const spaced = /^\s/.test(match[2]);
      // A build-stage flag (`docker build --target runtime`) is not a name.
      if (spaced && line.slice(match.index - 2, match.index) === "--") continue;
      // Plain MTG prose ("destroy target creature") stays allowed; joined forms do not.
      if (spaced && inflectedIn(follower, terms.mtgNouns, terms.suffixes)) continue;
      if (!inflectedIn(follower, terms.followers, terms.suffixes)) continue;
    }
    const term = match[3] ? `${match[1]}${/^\s/.test(match[2]) ? " " : match[2]}${match[3]}` : match[0];
    hits.push({ column: match.index + 1, term, rule: "phrase" });
  }
  return hits;
}

/** Scans one line (or a path, as line 0) and returns its hits, one per column. */
export function scanLine(file, line, terms) {
  let text = line;
  for (const entry of terms.allow) {
    if (entry.applies(file)) text = mask(text, entry.pattern);
  }
  if (terms.formatFile(file)) {
    for (const pattern of terms.formatPatterns) text = mask(text, pattern);
  }
  const hits = termHits(text, terms);
  if (!terms.rulesPath(file)) hits.push(...nameFormHits(text, terms));
  const seen = new Set();
  return hits
    .sort((left, right) => left.column - right.column)
    .filter((hit) => !seen.has(hit.column) && seen.add(hit.column));
}

/**
 * Scans a file's path and, unless its mode is path-only or `text` is null, its
 * contents. Exemptions are the caller's concern.
 */
export function scanFile(file, text, terms) {
  const mode = scanMode(file, terms);
  if (mode === "skip") return [];
  const hits = scanLine(file, file, terms).map((hit) => ({ path: file, line: 0, ...hit }));
  if (mode === "path" || text === null) return hits;
  const lines = text.replace(/^\uFEFF/, "").split(/\r?\n/);
  for (let index = 0; index < lines.length; index += 1) {
    if (mode === "heading" && !/^ {0,3}#{1,6}\s/.test(lines[index])) continue;
    for (const hit of scanLine(file, lines[index], terms)) hits.push({ path: file, line: index + 1, ...hit });
    if (mode === "heading") break;
  }
  return hits;
}

// ---------------------------------------------------------------------------
// Repository run

export function listFiles(root) {
  const result = spawnSync("git", ["ls-files", "-z", "--cached", "--others", "--exclude-standard"], {
    cwd: root,
    encoding: "utf8",
    maxBuffer: 64 * 1024 * 1024,
  });
  if (result.status !== 0) throw new Error(`git ls-files failed: ${result.stderr.trim()}`);
  return [...new Set(result.stdout.split("\0").filter(Boolean))].sort();
}

/** Reads a regular text file; returns null for a missing, non-regular, or binary file. */
function readText(absolute) {
  let stats;
  try {
    stats = lstatSync(absolute);
  } catch (error) {
    if (error.code === "ENOENT") return null;
    throw error;
  }
  if (!stats.isFile()) return null;
  const text = readFileSync(absolute, "utf8");
  return text.includes("\0") ? null : text;
}

export function runNamingCheck({ root, terms = loadTerms() }) {
  const files = listFiles(root);
  const active = activeChangesFrom(files);
  const hits = [];
  for (const file of files) {
    const mode = scanMode(file, terms);
    if (mode === "skip" || exemptionFor(file, terms, active)) continue;
    const text = mode === "path" ? null : readText(path.join(root, file));
    hits.push(...scanFile(file, text, terms));
  }
  return { hits, stale: staleExemptions(terms, files) };
}

export function formatHit(hit) {
  return `${hit.path}:${hit.line}:${hit.column}: ${hit.term} [${hit.rule}]`;
}

function repositoryRoot() {
  const result = spawnSync("git", ["rev-parse", "--show-toplevel"], { encoding: "utf8" });
  if (result.status !== 0) throw new Error("check_naming must run inside a Git work tree");
  return result.stdout.trim();
}

function main() {
  const { hits, stale } = runNamingCheck({ root: repositoryRoot() });
  for (const hit of hits) console.log(formatHit(hit));
  for (const entry of stale) {
    console.log(`scripts/naming/terms.json: exemption for ${entry.change} has expired (${entry.reason}); remove it`);
  }
  if (hits.length === 0 && stale.length === 0) {
    console.log("check_naming: no hits");
    return 0;
  }
  const files = new Set(hits.map((hit) => hit.path)).size;
  console.log(`check_naming: ${hits.length} hits in ${files} files, ${stale.length} expired exemptions`);
  return 1;
}

function isMain() {
  if (!process.argv[1]) return false;
  try {
    return realpathSync(process.argv[1]) === realpathSync(fileURLToPath(import.meta.url));
  } catch {
    return false;
  }
}

if (isMain()) {
  try {
    process.exitCode = main();
  } catch (error) {
    console.error(`check_naming: ${error.message}`);
    process.exitCode = 2;
  }
}
