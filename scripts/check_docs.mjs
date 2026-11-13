// Offline documentation quality checks for the current-state documentation set.
//
// The rules, scopes, and secret grammar follow design Decision 8 of the
// `curate-current-state-documentation` OpenSpec change. The file universe is the
// governance checker's Git candidate list (cached plus nonignored untracked), so an
// ignored local file never satisfies a reference.
import { readFileSync } from "node:fs";
import path from "node:path";
import { spawnSync } from "node:child_process";
import { pathToFileURL } from "node:url";

import {
  CANONICAL_LEGACY_ENTRIES,
  enumerateGitCandidates,
} from "./check_openspec_governance.mjs";

export const RULES = Object.freeze({
  links: "links",
  headings: "headings",
  basenames: "basenames",
  paths: "paths",
  commands: "commands",
  retired: "retired-corpus",
  decisions: "decision-records",
  localPaths: "machine-local-paths",
  secrets: "secrets",
});

export const PNPM_BUILTINS = Object.freeze(new Set([
  "install", "i", "add", "remove", "update", "exec", "dlx", "run", "store", "list", "why",
  "outdated", "--version",
]));

export const MIX_BUILTINS = Object.freeze(new Set([
  "compile", "deps.get", "deps.compile", "format", "test", "run", "help", "docs", "credo",
  "phx.server", "phx.routes", "phx.digest", "ecto.create", "ecto.migrate", "ecto.rollback",
  "ecto.drop", "tailwind", "tailwind.install", "esbuild", "esbuild.install",
]));

export const ALLOWED_LOCAL_DEFAULTS = Object.freeze(new Set(["postgres"]));

const DECISIONS_DIR = "docs/decisions/";
const DECISION_INDEX = "docs/decisions/decision-index.md";
const RECORD_FILE = /^(\d{4})-[a-z0-9]+(?:-[a-z0-9]+)*\.md$/;
const STATUS_VALUES = new Set(["Accepted", "Superseded"]);
const CURRENT_STATE_VALUES = new Set(["Current", "Not current", "Superseded"]);
const RETIRED_TERMS = Object.freeze([
  "docs/planning",
  "catalog-source-roadmap",
  "legacy-planning-manifest",
  "owner-plan",
]);
const MILESTONE_TOKEN = /(?<![A-Za-z0-9])(?:M\d+\.S\d+|M00\d)(?![A-Za-z0-9])/g;
const PLACEHOLDER_MARKERS = ["<", ">", "*", "{", "}", "$", "..."];
const LEGACY_PATHS = new Set(CANONICAL_LEGACY_ENTRIES.map((entry) => entry.path));

// ---------------------------------------------------------------------------
// Markdown scanning

/**
 * Splits Markdown into lines and marks fenced code. Prose lines have inline code spans
 * blanked out (replaced by spaces) so link extraction never sees link-shaped code.
 */
export function scanMarkdown(text) {
  const lines = text.split(/\r?\n/);
  const fenced = new Array(lines.length).fill(false);
  const prose = new Array(lines.length).fill("");
  const spanRanges = lines.map(() => []);
  const indentedCode = new Array(lines.length).fill(false);
  const codeSpans = [];
  const fenceLines = [];
  let fence = null;

  // YAML front matter is code: never prose, links, headings, or commands. A leading `---`
  // counts as front matter only when a YAML `key:` line follows it; otherwise it is a rule.
  let bodyStart = 0;
  if (lines[0] === "---" && /^[A-Za-z_][\w-]*:(?:\s|$)/.test(lines[1] ?? "")) {
    const close = lines.findIndex((line, index) => index > 0 && /^(?:---|\.\.\.)\s*$/.test(line));
    if (close > 0) {
      for (let index = 0; index <= close; index += 1) fenced[index] = true;
      bodyStart = close + 1;
    }
  }

  let inList = false;
  lines.forEach((line, index) => {
    if (index < bodyStart) return;
    const fenceMatch = /^\s*(`{3,}|~{3,})(.*)$/.exec(line);
    if (fence) {
      fenced[index] = true;
      if (fenceMatch && fenceMatch[1][0] === fence.char && fenceMatch[1].length >= fence.length
        && fenceMatch[2].trim() === "") {
        fence = null;
      } else {
        fenceLines.push({ line: index + 1, text: line });
      }
      return;
    }
    if (fenceMatch) {
      fence = { char: fenceMatch[1][0], length: fenceMatch[1].length };
      fenced[index] = true;
      return;
    }
    // Indented code block: four or more columns of indent outside a list, after a blank
    // line or another indented code line.
    const indent = /^(?: {4,}|\t)/.test(line);
    const blankBefore = index === 0 || lines[index - 1].trim() === "";
    if (/^ {0,3}(?:[-*+]|\d+[.)])\s/.test(line)) inList = true;
    else if (line.trim() !== "" && !/^\s/.test(line)) inList = false;
    if (indent && line.trim() !== "" && !inList && (blankBefore || indentedCode[index - 1])) {
      // Indented code is code: no links, anchors, code spans, or commands come from it.
      indentedCode[index] = true;
      return;
    }
    const { blanked, spans } = blankInlineCode(line);
    prose[index] = blanked;
    for (const span of spans) {
      codeSpans.push({ line: index + 1, text: span.text });
      spanRanges[index].push([span.start, span.end]);
    }
  });

  return { lines, fenced, prose, codeSpans, fenceLines, spanRanges, indentedCode };
}

function blankInlineCode(line) {
  const spans = [];
  let out = "";
  let index = 0;
  while (index < line.length) {
    if (line[index] !== "`") {
      out += line[index];
      index += 1;
      continue;
    }
    let runEnd = index;
    while (line[runEnd] === "`") runEnd += 1;
    const run = line.slice(index, runEnd);
    let search = runEnd;
    let close = -1;
    while (search < line.length) {
      const found = line.indexOf(run, search);
      if (found < 0) break;
      let after = found + run.length;
      if (line[after] === "`" || line[found - 1] === "`") {
        while (line[after] === "`") after += 1;
        search = after;
        continue;
      }
      close = found;
      break;
    }
    if (close < 0) {
      out += run;
      index = runEnd;
      continue;
    }
    spans.push({ text: line.slice(runEnd, close).trim(), start: index, end: close + run.length });
    out += " ".repeat(close + run.length - index);
    index = close + run.length;
  }
  return { blanked: out, spans };
}

const HEADING = /^ {0,3}(#{1,6})(?:[ \t]+(.*?))?(?:[ \t]+#+)?[ \t]*$/;
const SETEXT_UNDERLINE = /^ {0,3}(?:=+|-+)[ \t]*$/;
const NOT_SETEXT_TEXT = /^\s*(?:$|[-*+>|#]|\d+[.)]\s|(?:=+|-+)\s*$)/;

/** Returns `[{ line, text, base, slug }]` for ATX and setext headings outside fenced code. */
export function extractHeadings(scan) {
  const headings = [];
  const seen = new Map();
  scan.lines.forEach((line, index) => {
    if (scan.fenced[index] || scan.indentedCode[index]) return;
    let text;
    const match = HEADING.exec(line);
    if (match && match[2] !== undefined) {
      text = match[2];
    } else if (!match && index + 1 < scan.lines.length && !scan.fenced[index + 1]
      && SETEXT_UNDERLINE.test(scan.lines[index + 1]) && !NOT_SETEXT_TEXT.test(line)) {
      text = line.trim();
    } else {
      return;
    }
    const base = githubSlug(text);
    const count = seen.get(base) || 0;
    seen.set(base, count + 1);
    headings.push({
      line: index + 1,
      text,
      base,
      slug: count === 0 ? base : `${base}-${count}`,
    });
  });
  return headings;
}

/** GitHub heading anchor slug: lowercased, punctuation removed, spaces to hyphens. */
export function githubSlug(text) {
  return text
    .replace(/!?\[([^\]]*)\]\([^)]*\)/g, "$1")
    .replace(/<[^>]+>/g, "")
    .replace(/`/g, "")
    .trim()
    .toLowerCase()
    .replace(/[^\p{L}\p{M}\p{N}\p{Pc}\- ]/gu, "")
    .replace(/ /g, "-");
}

const INLINE_LINK = /!?\[(?:[^[\]\\]|\\.|\[(?:[^[\]\\]|\\.)*\])*\]\(\s*(<[^>]*>|[^\s)]+)(?:\s+(?:"[^"]*"|'[^']*'|\([^)]*\)))?\s*\)/g;
const REFERENCE_DEFINITION = /^ {0,3}\[[^\]]+\]:\s*(<[^>]*>|\S+)/;
const HTML_HREF = /<a\s[^>]*?\bhref\s*=\s*["']([^"']+)["']/gi;

/** Returns `[{ line, target }]` for inline links, images, reference definitions, and HTML `<a href>` in prose. */
export function extractLinks(scan) {
  const links = [];
  scan.prose.forEach((line, index) => {
    if (scan.fenced[index]) return;
    const definition = REFERENCE_DEFINITION.exec(line);
    if (definition) links.push({ line: index + 1, target: stripAngles(definition[1]) });
    for (const match of line.matchAll(INLINE_LINK)) {
      links.push({ line: index + 1, target: stripAngles(match[1]) });
    }
    for (const match of line.matchAll(HTML_HREF)) {
      links.push({ line: index + 1, target: match[1] });
    }
  });
  return links;
}

function stripAngles(target) {
  return target.startsWith("<") && target.endsWith(">") ? target.slice(1, -1) : target;
}

function htmlAnchors(text) {
  const anchors = new Set();
  for (const match of text.matchAll(/\b(?:id|name)\s*=\s*["']([^"']+)["']/g)) {
    anchors.add(match[1].toLowerCase());
  }
  return anchors;
}

// ---------------------------------------------------------------------------
// Secret grammar

const FINAL_SECRET_WORDS = new Set(["password", "passwd", "pwd", "secret", "token", "apikey"]);

/** Splits a key on `_ - . :`, lower-to-upper case boundaries, and acronym boundaries. */
export function splitKeyWords(key) {
  return key
    .replace(/([a-z0-9])([A-Z])/g, "$1 $2")
    .replace(/([A-Z]+)([A-Z][a-z])/g, "$1 $2")
    .split(/[\s_.:-]+/)
    .filter(Boolean);
}

/** True when the key's final word (or final two words, `api key`) names a credential. */
export function isSecretKey(key) {
  const words = splitKeyWords(key).map((word) => word.toLowerCase());
  if (words.length === 0) return false;
  const last = words.at(-1);
  if (FINAL_SECRET_WORDS.has(last)) return true;
  return words.length >= 2 && words.at(-2) === "api" && last === "key";
}

const SHELL_DEFAULT = /^\$\{([A-Za-z_]\w*)(?::?-)(.*)\}$/s;

function unquote(raw) {
  if (raw.length >= 2 && (raw[0] === '"' || raw[0] === "'") && raw.at(-1) === raw[0]) {
    return { value: raw.slice(1, -1), quoted: true };
  }
  return { value: raw, quoted: false };
}

/** True when a value is a placeholder rather than a credential. */
export function isPlaceholder(value) {
  return /^<[^<>]*>$/.test(value)
    || /^\$\{[A-Za-z_]\w*\}$/.test(value)
    || /^\$[A-Za-z_]\w*$/.test(value)
    || /^%[A-Za-z_]\w*%$/.test(value)
    || /^[*xX.]+$/.test(value)
    || value === "REDACTED";
}

/**
 * Decides whether an assignment value is reportable secret-like material. `keyMatches`
 * says whether the enclosing assignment's key matches the key grammar.
 */
export function isSecretValue(raw, keyMatches) {
  const { value, quoted } = unquote(raw.trim());
  if (!quoted && /^(?:-?\d+(?:\.\d+)?|true|false|null|nil)$/i.test(value)) return false;
  const shellDefault = SHELL_DEFAULT.exec(value);
  if (shellDefault) {
    if (!keyMatches && !isSecretKey(shellDefault[1])) return false;
    return isSecretValue(shellDefault[2], true);
  }
  if (!keyMatches) return false;
  if (isPlaceholder(value)) return false;
  if (ALLOWED_LOCAL_DEFAULTS.has(value)) return false;
  return value.length >= 6;
}

const QUOTED = String.raw`"(?:[^"\\]|\\.)*"|'(?:[^'\\]|\\.)*'`;
const YAML_FORM = 1; // index of the YAML/keyword pattern below
const ASSIGNMENT_PATTERNS = Object.freeze([
  // JSON or code: "key": "value" (also 'key': value)
  new RegExp(String.raw`(["'])([A-Za-z_][\w.:-]*)\1\s*(?::|=>)\s*(${QUOTED}|\$\{[^}]*\}|[^\s,}\]\x60]+)`, "g"),
  // YAML or keyword code: key: "value" anywhere, or key: value as the last token of the
  // line or of an inline code span
  new RegExp(String.raw`(?<![\w"'.:/-])()([A-Za-z_][\w.-]*)\s*:\s+(${QUOTED}|(?:\$\{[^}]*\}|[^\s,}\]#\x60]+)(?=\x60|\s*(?:#.*)?$))`, "g"),
  // Shell, env, or connection string: KEY=value or KEY = "value"
  new RegExp(String.raw`(?<![\w.:/-])(?:--)?()([A-Za-z_][\w.:-]*)(?:=(?!=)(${QUOTED}|[^\s;'"\x60&|),]+)|\s+=\s+(${QUOTED}))`, "g"),
]);
const LOOSE_SHELL_DEFAULT = /\$\{([A-Za-z_]\w*)(:?-)([^}]*)\}/g;
const URL_CREDENTIAL = /\b[a-z][a-z0-9+.-]*:\/\/([^\s/:@`]+):([^\s/@`]+)@/gi;

function knownFormats() {
  // Patterns are assembled from fragments so this source file carries no token-shaped literal.
  return [
    ["PEM private key", new RegExp(["-----BEGIN", "(?:[A-Z]+ )*PRIVATE", "KEY-----"].join(" "))],
    ["GitHub token", new RegExp(`\\b(?:gh[pousr]_[A-Za-z0-9]{36,}|${"github"}_pat_[A-Za-z0-9_]{22,})`)],
    ["AWS access key ID", new RegExp(`\\b(?:${"AK"}IA|${"AS"}IA)[0-9A-Z]{16}\\b`)],
    ["Slack token", new RegExp(`\\b${"xo"}x[abposr]-[A-Za-z0-9-]{10,}`)],
    ["OpenAI-style secret key", new RegExp(`\\b${"s"}k-(?:proj-)?[A-Za-z0-9_-]{20,}`)],
    ["JWT", new RegExp(`\\b${"ey"}J[A-Za-z0-9_-]{7,}\\.${"ey"}J[A-Za-z0-9_-]{7,}\\.[A-Za-z0-9_-]{10,}`)],
  ];
}
const KNOWN_FORMATS = knownFormats();

function inCode(scan, index, position) {
  if (!scan) return true;
  if (scan.fenced[index] || scan.indentedCode[index]) return true;
  return scan.spanRanges[index].some(([start, end]) => position >= start && position < end);
}

/**
 * Returns `[{ line, message }]` secret findings for a file's text. Values are never echoed.
 * In Markdown, an unquoted YAML-form value counts only inside fenced or inline code, so
 * prose such as "Password: Accepted" is not a credential.
 */
export function findSecrets(text, { markdown = false } = {}) {
  const scan = markdown ? scanMarkdown(text) : null;
  const findings = [];
  const seen = new Set();
  const report = (line, column, message) => {
    const key = `${line}:${column}`;
    if (seen.has(key)) return;
    seen.add(key);
    findings.push({ line, message });
  };

  text.split(/\r?\n/).forEach((line, index) => {
    const lineNo = index + 1;
    for (const [name, pattern] of KNOWN_FORMATS) {
      if (pattern.test(line)) report(lineNo, `format:${name}`, `${name} (value masked)`);
    }
    ASSIGNMENT_PATTERNS.forEach((pattern, patternIndex) => {
      for (const match of line.matchAll(pattern)) {
        const key = match[2];
        const raw = match[3] ?? match[4];
        if (raw === undefined) continue;
        const valueAt = match.index + match[0].length - raw.length;
        if (patternIndex === YAML_FORM && !/^["']|^\$\{/.test(raw) && !inCode(scan, index, valueAt)) continue;
        if (isSecretValue(raw, isSecretKey(key))) {
          report(lineNo, String(valueAt), `credential-like value for key "${key}" (value masked)`);
        }
      }
    });
    for (const match of line.matchAll(LOOSE_SHELL_DEFAULT)) {
      if (!isSecretKey(match[1])) continue;
      if (isSecretValue(match[3], true)) {
        report(lineNo, String(match.index), `credential-like shell default for "${match[1]}" (value masked)`);
      }
    }
    for (const match of line.matchAll(URL_CREDENTIAL)) {
      if (isSecretValue(match[2], true)) {
        report(lineNo, `url:${match.index}`, "credential embedded in URL (value masked)");
      }
    }
  });
  return findings;
}

const MACHINE_LOCAL = Object.freeze([
  ["macOS user home", /(?<![\w.~/-])(?<!\b[A-Za-z]:)\/Users\/[^/\s)\]>"'\x60,]+(?:\/|$|(?=[\s)\]>"'\x60,]))/],
  ["Linux home", /(?<![\w.~/-])(?<!\b[A-Za-z]:)\/home\/[^/\s)\]>"'\x60,]+(?:\/|$|(?=[\s)\]>"'\x60,]))/],
  ["Windows user profile", /\b[A-Za-z]:[\\/]+Users[\\/]+/i],
  ["macOS per-user temp root", /(?<![\w.~-])(?:\/private)?\/var\/folders\//],
  ["file URL", /\bfile:\/\/(?:\/|[A-Za-z]:)/i],
]);

/** Returns `[{ line, message }]` machine-local path findings. */
export function findMachineLocalPaths(text) {
  const findings = [];
  text.split(/\r?\n/).forEach((line, index) => {
    for (const [name, pattern] of MACHINE_LOCAL) {
      if (pattern.test(line)) findings.push({ line: index + 1, message: `${name} absolute path` });
    }
  });
  return findings;
}

// ---------------------------------------------------------------------------
// Repository context

function readText(root, repoPath) {
  try {
    return readFileSync(path.join(root, repoPath), "utf8");
  } catch {
    return null;
  }
}

function isPlaceholderToken(token) {
  return PLACEHOLDER_MARKERS.some((marker) => token.includes(marker))
    || /(?:^|\/):[A-Za-z_]/.test(token);
}

function parseMixExs(text) {
  const result = { aliases: new Set(), extras: null, extrasLine: 1 };
  if (text === null) return result;

  const aliasesStart = text.search(/defp\s+aliases\s+do/);
  if (aliasesStart >= 0) {
    const block = text.slice(aliasesStart, findBlockEnd(text, aliasesStart));
    for (const match of block.matchAll(/^\s*(?:"([^"]+)"|([a-z_][\w.]*)):\s*\[/gm)) {
      result.aliases.add(match[1] ?? match[2]);
    }
  }

  const docsStart = text.search(/defp\s+docs\s+do/);
  if (docsStart >= 0) {
    const block = text.slice(docsStart, findBlockEnd(text, docsStart));
    const extrasAt = block.search(/\bextras:/);
    if (extrasAt >= 0) {
      result.extrasLine = text.slice(0, docsStart + extrasAt).split("\n").length;
      const rest = block.slice(extrasAt + "extras:".length).trimStart();
      if (rest.startsWith("[")) {
        const listText = rest.slice(0, matchingBracket(rest) + 1);
        result.extras = [...listText.matchAll(/(?:^|[[,{])\s*"([^"]+)"/gm)].map((match) => match[1]);
      } else {
        result.extras = "not-a-list";
      }
    }
  }
  return result;
}

function findBlockEnd(text, start) {
  const next = text.slice(start + 1).search(/\n\s*defp?\s/);
  return next < 0 ? text.length : start + 1 + next + 1;
}

function matchingBracket(text) {
  let depth = 0;
  for (let index = 0; index < text.length; index += 1) {
    if (text[index] === "[") depth += 1;
    if (text[index] === "]") {
      depth -= 1;
      if (depth === 0) return index;
    }
  }
  return text.length - 1;
}

function readJson(root, repoPath) {
  const text = readText(root, repoPath);
  if (text === null) return null;
  try {
    return JSON.parse(text);
  } catch {
    return null;
  }
}

function workspacePackages(root, universe) {
  const packages = new Map();
  const text = readText(root, "pnpm-workspace.yaml");
  if (text === null) return packages;
  const block = /^packages:\s*\n((?:[ \t]+-.*\n?)+)/m.exec(text);
  if (!block) return packages;
  for (const match of block[1].matchAll(/-\s*["']?([^"'\s#]+)["']?/g)) {
    const pattern = match[1].replace(/\/$/, "");
    const regex = new RegExp(`^${pattern.split("*").map(escapeRegex).join("[^/]+")}/package\\.json$`);
    for (const candidate of universe) {
      if (!regex.test(candidate)) continue;
      const manifest = readJson(root, candidate);
      if (!manifest) continue;
      const dir = path.posix.dirname(candidate);
      const entry = { dir, scripts: new Set(Object.keys(manifest.scripts || {})) };
      if (manifest.name) packages.set(manifest.name, entry);
      packages.set(dir, entry);
      packages.set(`./${dir}`, entry);
    }
  }
  return packages;
}

function escapeRegex(text) {
  return text.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
}

export function buildContext(root, { spawn = spawnSync } = {}) {
  const candidates = enumerateGitCandidates(root, spawn);
  const universe = new Set(candidates.map((candidate) => candidate.path));
  const tracked = candidates.filter((candidate) => candidate.indexEntries.length > 0);
  const topLevel = new Set();
  const rootFiles = new Set();
  for (const candidate of tracked) {
    const slash = candidate.path.indexOf("/");
    if (slash < 0) rootFiles.add(candidate.path);
    else topLevel.add(candidate.path.slice(0, slash));
  }
  const directories = new Set();
  for (const repoPath of universe) {
    let dir = path.posix.dirname(repoPath);
    while (dir !== ".") {
      directories.add(dir);
      dir = path.posix.dirname(dir);
    }
  }

  const presentLegacy = new Set([...LEGACY_PATHS].filter((legacy) => universe.has(legacy)));
  const currentDocs = [...universe]
    .filter((repoPath) => repoPath === "README.md" || repoPath === "AGENTS.md"
      || (repoPath.startsWith("docs/") && repoPath.endsWith(".md")))
    .filter((repoPath) => !presentLegacy.has(repoPath))
    .sort();

  const rootPackage = readJson(root, "package.json");
  const mixExs = readText(root, "mix.exs");
  const mixTasks = new Set();
  for (const repoPath of universe) {
    const match = /^src\/lib\/mix\/tasks\/(?:.*\/)?([^/]+)\.ex$/.exec(repoPath);
    if (match) mixTasks.add(match[1]);
  }

  return {
    root,
    universe,
    directories,
    topLevel,
    rootFiles,
    currentDocs,
    currentDocSet: new Set(currentDocs),
    rootScripts: new Set(Object.keys(rootPackage?.scripts || {})),
    workspace: workspacePackages(root, universe),
    mix: { present: mixExs !== null, ...parseMixExs(mixExs) },
    mixTasks,
    texts: new Map(),
    scans: new Map(),
    headingCache: new Map(),
  };
}

function textOf(context, repoPath) {
  if (!context.texts.has(repoPath)) context.texts.set(repoPath, readText(context.root, repoPath));
  return context.texts.get(repoPath);
}

function scanOf(context, repoPath) {
  if (!context.scans.has(repoPath)) {
    const text = textOf(context, repoPath);
    context.scans.set(repoPath, text === null ? null : scanMarkdown(text));
  }
  return context.scans.get(repoPath);
}

function anchorsOf(context, repoPath) {
  if (!context.headingCache.has(repoPath)) {
    const scan = scanOf(context, repoPath);
    const anchors = new Set();
    if (scan) {
      for (const heading of extractHeadings(scan)) anchors.add(heading.slug);
      for (const anchor of htmlAnchors(scan.lines.join("\n"))) anchors.add(anchor);
    }
    context.headingCache.set(repoPath, anchors);
  }
  return context.headingCache.get(repoPath);
}

// ---------------------------------------------------------------------------
// Rules

function linkScope(context) {
  const scope = new Set(context.currentDocs);
  for (const repoPath of context.universe) {
    if (!repoPath.endsWith(".md")) continue;
    if (repoPath.startsWith("openspec/specs/")) scope.add(repoPath);
    if (repoPath.startsWith("openspec/changes/") && !repoPath.startsWith("openspec/changes/archive/")
      && repoPath.split("/").length > 3) {
      scope.add(repoPath);
    }
  }
  return [...scope].sort();
}

/** Resolves a relative link. Returns `{ external }`, `{ escapes }`, or `{ path, anchor }`. */
export function resolveLink(fromPath, target) {
  if (/^[a-z][a-z0-9+.-]*:/i.test(target)) return { external: target.split(":")[0].toLowerCase() };
  const hashIndex = target.indexOf("#");
  const rawPath = hashIndex < 0 ? target : target.slice(0, hashIndex);
  const anchor = hashIndex < 0 ? null : target.slice(hashIndex + 1);
  const pathPart = rawPath.split("?")[0];
  let decoded;
  try {
    decoded = decodeURIComponent(pathPart);
  } catch {
    decoded = pathPart;
  }
  if (decoded === "") return { path: fromPath, anchor, sameFile: true };
  const joined = decoded.startsWith("/")
    ? decoded.slice(1)
    : path.posix.join(path.posix.dirname(fromPath), decoded);
  const normalized = path.posix.normalize(joined).replace(/\/$/, "");
  if (normalized === ".." || normalized.startsWith("../")) return { escapes: true };
  return { path: normalized === "." ? "" : normalized, anchor, sameFile: false };
}

function checkLinks(context, diagnostics) {
  const currentBasenames = new Set(context.currentDocs.map((doc) => path.posix.basename(doc)));
  for (const source of linkScope(context)) {
    const scan = scanOf(context, source);
    if (!scan) continue;
    for (const { line, target } of extractLinks(scan)) {
      const resolved = resolveLink(source, target);
      if (resolved.external) continue;
      if (resolved.escapes) {
        diagnostics.push({ file: source, line, rule: RULES.links, message: `link "${target}" leaves the repository` });
        continue;
      }
      const isFile = context.universe.has(resolved.path);
      const isDir = resolved.path === "" || context.directories.has(resolved.path);
      if (!isFile && !isDir) {
        diagnostics.push({ file: source, line, rule: RULES.links, message: `link target "${target}" is not a repository file or directory` });
        continue;
      }
      if (isFile && context.currentDocSet.has(source) && resolved.path.endsWith(".md")
        && !context.currentDocSet.has(resolved.path) && currentBasenames.has(path.posix.basename(resolved.path))) {
        diagnostics.push({
          file: source,
          line,
          rule: RULES.links,
          message: `link "${target}" shares its basename with a current document, so generated docs would misroute it`,
        });
      }
      if (resolved.anchor && isFile && resolved.path.endsWith(".md")) {
        const anchor = decodeAnchor(resolved.anchor);
        if (!anchorsOf(context, resolved.path).has(anchor)) {
          diagnostics.push({ file: source, line, rule: RULES.links, message: `anchor "#${resolved.anchor}" does not match a heading in ${resolved.path}` });
        }
      }
    }
  }
}

function decodeAnchor(anchor) {
  try {
    return decodeURIComponent(anchor).toLowerCase();
  } catch {
    return anchor.toLowerCase();
  }
}

function checkHeadings(context, diagnostics) {
  for (const doc of context.currentDocs) {
    const scan = scanOf(context, doc);
    if (!scan) continue;
    const first = new Map();
    for (const heading of extractHeadings(scan)) {
      if (first.has(heading.base)) {
        diagnostics.push({
          file: doc,
          line: heading.line,
          rule: RULES.headings,
          message: `heading "${heading.text}" repeats the anchor of line ${first.get(heading.base)}`,
        });
      } else {
        first.set(heading.base, heading.line);
      }
    }
  }
}

function checkBasenames(context, diagnostics) {
  const byBasename = new Map();
  for (const doc of context.currentDocs) {
    const base = path.posix.basename(doc);
    if (!byBasename.has(base)) byBasename.set(base, []);
    byBasename.get(base).push(doc);
  }
  for (const [base, docs] of byBasename) {
    if (docs.length < 2) continue;
    for (const doc of docs) {
      diagnostics.push({ file: doc, line: 1, rule: RULES.basenames, message: `basename "${base}" is shared by ${docs.join(", ")}` });
    }
  }

  if (!context.mix.present) return;
  const line = context.mix.extrasLine;
  const { extras } = context.mix;
  if (extras === null) {
    diagnostics.push({ file: "mix.exs", line, rule: RULES.basenames, message: "docs/0 has no explicit extras list" });
    return;
  }
  if (extras === "not-a-list") {
    diagnostics.push({ file: "mix.exs", line, rule: RULES.basenames, message: "docs/0 extras must be an explicit list" });
    return;
  }
  const extrasBasenames = new Map();
  for (const entry of extras) {
    if (!context.universe.has(entry)) {
      diagnostics.push({ file: "mix.exs", line, rule: RULES.basenames, message: `extras entry "${entry}" is not a repository file` });
    }
    const base = path.posix.basename(entry);
    if (extrasBasenames.has(base)) {
      diagnostics.push({ file: "mix.exs", line, rule: RULES.basenames, message: `extras entries "${extrasBasenames.get(base)}" and "${entry}" share a basename` });
    } else {
      extrasBasenames.set(base, entry);
    }
  }
  const listed = new Set(extras);
  for (const doc of context.currentDocs) {
    if (!listed.has(doc)) {
      diagnostics.push({ file: "mix.exs", line, rule: RULES.basenames, message: `current document "${doc}" is missing from extras` });
    }
  }
}

function checkPaths(context, diagnostics) {
  for (const doc of context.currentDocs) {
    const scan = scanOf(context, doc);
    if (!scan) continue;
    for (const { line, text } of scan.codeSpans) {
      if (/\s/.test(text) || text === "") continue;
      if (isPlaceholderToken(text)) continue;
      const literal = text.replace(/#.*$/, "").replace(/:\d+(?:-\d+)?$/, "");
      const first = literal.split("/")[0];
      const isTopDir = literal.includes("/") && context.topLevel.has(first);
      const isRootFile = context.rootFiles.has(first);
      if (!isTopDir && !isRootFile) continue;
      if (/\/\d+$/.test(literal)) continue; // Elixir name/arity such as docs/0
      const normalized = literal.replace(/\/$/, "");
      if (context.universe.has(normalized) || context.directories.has(normalized)) continue;
      diagnostics.push({ file: doc, line, rule: RULES.paths, message: `path "${text}" is not a repository file or directory` });
    }
  }
}

function commandSnippets(scan) {
  return [
    ...scan.codeSpans,
    ...scan.fenceLines,
  ];
}

function cleanToken(token) {
  return token.replace(/^[`"'(]+/, "").replace(/[`"',;)]+$/, "");
}

function commandTokens(rest) {
  const tokens = [];
  for (const raw of rest.trim().split(/\s+/)) {
    if (["&&", "||", "|", ";", "\\"].includes(raw)) break;
    const token = cleanToken(raw);
    tokens.push(token);
    if (/[;)]$/.test(raw)) break;
  }
  return tokens;
}

function checkPnpm(context, tokens) {
  let index = 0;
  let pkg = null;
  const first = tokens[index] ?? "";
  if (first === "--filter" || first === "-F" || first.startsWith("--filter=")) {
    const inline = first.startsWith("--filter=");
    const selector = inline ? first.slice("--filter=".length) : tokens[index + 1];
    if (!selector || isPlaceholderToken(selector)) return null;
    pkg = context.workspace.get(selector);
    if (!pkg) return `pnpm --filter "${selector}" names no workspace package`;
    index += inline ? 1 : 2;
  }
  let name = tokens[index];
  if (name === undefined || name === "") return null;
  if (name.startsWith("-") && !PNPM_BUILTINS.has(name)) return `unsupported pnpm flag "${name}"`;
  if (name === "run") {
    name = tokens[index + 1];
    if (name === undefined || name === "" || name.startsWith("-")) return null;
  } else if (PNPM_BUILTINS.has(name)) {
    return null;
  }
  if (isPlaceholderToken(name)) return null;
  const scripts = pkg ? pkg.scripts : context.rootScripts;
  if (scripts.has(name)) return null;
  return pkg
    ? `pnpm script "${name}" is not defined in ${pkg.dir}/package.json`
    : `pnpm command "${name}" is neither a root package.json script nor a pnpm built-in`;
}

function checkMix(context, tokens) {
  const name = tokens[0];
  if (!name || name.startsWith("-") || isPlaceholderToken(name)) return null;
  if (!/^[a-z][\w]*(?:\.[\w]+)*$/.test(name)) return null;
  if (MIX_BUILTINS.has(name) || context.mixTasks.has(name) || context.mix.aliases.has(name)) return null;
  return `mix task "${name}" is not a project task, mix.exs alias, or listed built-in`;
}

// `pnpm`/`mix` count only in command position: at the start of the snippet or after a prompt
// (`$ `), `&&`, `||`, `|`, or `;`, optionally preceded by environment assignments, or as
// the command run by `iex -S` or by `docker compose exec|run [flags] <service>` (also
// `docker-compose`), with an optional `env` prefix.
const COMMAND_POSITION = new RegExp([
  "(?:^|\\$ |&&|\\|\\|?|;|\\biex\\s+-S",
  "|\\bdocker(?:\\s+|-)compose\\s+(?:-\\S+\\s+(?:[^-\\s]\\S*\\s+)?)*?(?:exec|run)\\s+(?:-\\S+\\s+(?:[^-\\s]\\S*\\s+)?)*?[\\w.-]+\\s",
  ")\\s*(?:env\\s+)?(?:[A-Za-z_][A-Za-z0-9_]*=\\S*\\s+)*(pnpm|mix)(?=\\s)",
].join(""), "g");

function checkCommands(context, diagnostics) {
  for (const doc of context.currentDocs) {
    const scan = scanOf(context, doc);
    if (!scan) continue;
    for (const { line, text } of commandSnippets(scan)) {
      for (const match of text.matchAll(COMMAND_POSITION)) {
        const tokens = commandTokens(text.slice(match.index + match[0].length));
        const problem = match[1] === "pnpm" ? checkPnpm(context, tokens) : checkMix(context, tokens);
        if (problem) diagnostics.push({ file: doc, line, rule: RULES.commands, message: problem });
      }
    }
  }
}

function checkRetired(context, diagnostics) {
  for (const doc of context.currentDocs) {
    const text = textOf(context, doc);
    if (text === null) continue;
    text.split(/\r?\n/).forEach((line, index) => {
      for (const term of RETIRED_TERMS) {
        if (line.includes(term)) {
          diagnostics.push({ file: doc, line: index + 1, rule: RULES.retired, message: `retired planning reference "${term}"` });
        }
      }
      for (const match of line.matchAll(MILESTONE_TOKEN)) {
        diagnostics.push({ file: doc, line: index + 1, rule: RULES.retired, message: `retired milestone token "${match[0]}"` });
      }
    });
  }
}

function metadataValue(scan, label) {
  for (let index = 0; index < scan.lines.length; index += 1) {
    if (scan.fenced[index]) continue;
    const match = new RegExp(`^\\s*[-*]\\s+${label}:\\s*(.*?)\\s*$`).exec(scan.lines[index]);
    if (match) return { value: match[1], line: index + 1 };
  }
  return null;
}

function checkDecisionRecords(context, diagnostics) {
  const files = [...context.universe].filter((repoPath) => repoPath.startsWith(DECISIONS_DIR)).sort();
  if (files.length === 0) return;
  const records = new Map();
  const push = (file, line, message) => diagnostics.push({ file, line, rule: RULES.decisions, message });

  for (const file of files) {
    const name = file.slice(DECISIONS_DIR.length);
    if (file === DECISION_INDEX) continue;
    const match = RECORD_FILE.exec(name);
    if (!match) {
      push(file, 1, "unexpected file in docs/decisions; records are NNNN-kebab-title.md");
      continue;
    }
    const scan = scanOf(context, file);
    if (!scan) continue;
    const title = extractHeadings(scan).find((heading) => /^#\s/.test(scan.lines[heading.line - 1].trimStart()));
    const titleNumber = title && /^(\d{4})\.\s+\S/.exec(title.text);
    if (!titleNumber || titleNumber[1] !== match[1]) {
      push(file, title ? title.line : 1, `title must be "# ${match[1]}. Title" to match the filename`);
    }
    const status = metadataValue(scan, "Status");
    const current = metadataValue(scan, "Current state");
    if (!status || !STATUS_VALUES.has(status.value)) {
      push(file, status ? status.line : 1, "Status must be Accepted or Superseded");
    }
    if (!current || !CURRENT_STATE_VALUES.has(current.value)) {
      push(file, current ? current.line : 1, "Current state must be Current, Not current, or Superseded");
    }
    const headings = extractHeadings(scan);
    if (current?.value === "Not current" && !headings.some((heading) => heading.base === "becomes-current-when")) {
      push(file, current.line, 'a Not current record needs a "Becomes Current When" section');
    }
    if (status?.value === "Superseded" || current?.value === "Superseded") {
      const successor = metadataValue(scan, "Superseded by");
      const successorLink = successor && [...successor.value.matchAll(INLINE_LINK)]
        .map((link) => resolveLink(file, stripAngles(link[1])))
        .find((resolved) => resolved.path && resolved.path.startsWith(DECISIONS_DIR)
          && RECORD_FILE.test(resolved.path.slice(DECISIONS_DIR.length)) && context.universe.has(resolved.path));
      if (!successorLink) {
        push(file, successor ? successor.line : 1, "a superseded record needs a resolving \"Superseded by\" record link");
      }
    }
    records.set(file, { status: status?.value, current: current?.value });
  }

  for (const file of files) {
    if (!file.endsWith(".md")) continue;
    const scan = scanOf(context, file);
    if (!scan) continue;
    for (const { line, target } of extractLinks(scan)) {
      const resolved = resolveLink(file, target);
      if (resolved.external) {
        if (resolved.external !== "https") {
          push(file, line, `link "${target}" uses a scheme decision records may not link`);
        }
        continue;
      }
      if (resolved.escapes) continue; // reported by the links rule
      if (resolved.sameFile) continue;
      const allowed = resolved.path.startsWith("openspec/specs/")
        || resolved.path.startsWith("openspec/changes/archive/")
        || (resolved.path.startsWith(DECISIONS_DIR) && resolved.path.endsWith(".md")
          && !resolved.path.slice(DECISIONS_DIR.length).includes("/"));
      if (!allowed) {
        push(file, line, `link "${target}" is outside the decision-record allow-list (main specs, archived changes, records, and the index)`);
      }
    }
  }

  if (!context.universe.has(DECISION_INDEX)) {
    if (records.size > 0) push(DECISION_INDEX, 1, "the decision index is missing");
    return;
  }
  const indexScan = scanOf(context, DECISION_INDEX);
  if (!indexScan) return;
  const { rows, hasColumns, duplicates } = indexRows(indexScan);
  for (const duplicate of duplicates) {
    push(DECISION_INDEX, duplicate.line, `index lists ${duplicate.record} more than once`);
  }
  if (!hasColumns) push(DECISION_INDEX, 1, "the index needs a table with Status and Current state columns");
  for (const [record, meta] of records) {
    const row = rows.get(record);
    if (!row) {
      push(DECISION_INDEX, 1, `record ${record} is not listed in the index`);
      continue;
    }
    if (row.status !== meta.status || row.current !== meta.current) {
      push(DECISION_INDEX, row.line, `index row for ${record} disagrees with the record's Status or Current state`);
    }
  }
  for (const [record, row] of rows) {
    if (!records.has(record)) push(DECISION_INDEX, row.line, `index lists ${record}, which is not a record file`);
  }
}

function tableCells(line) {
  return line.trim().replace(/^\|/, "").replace(/\|$/, "").split("|").map((cell) => cell.trim());
}

/**
 * Reads index tables whose header names Status and Current state. Columns are found by
 * position; a combined "Status / Current state" cell is split on "/". Each row is keyed by
 * its first record link only.
 */
function indexRows(scan) {
  const rows = new Map();
  const duplicates = [];
  let hasColumns = false;
  let columns = null;
  scan.lines.forEach((line, index) => {
    if (scan.fenced[index] || !line.trim().startsWith("|")) {
      columns = null;
      return;
    }
    const cells = tableCells(scan.prose[index]);
    if (columns === null) {
      const header = cells.map((cell) => cell.toLowerCase());
      const combined = header.findIndex((cell) => /status/.test(cell) && /current state/.test(cell));
      const status = header.findIndex((cell) => cell === "status");
      const current = header.findIndex((cell) => cell === "current state");
      if (combined >= 0) columns = { combined };
      else if (status >= 0 && current >= 0) columns = { status, current };
      else columns = false;
      if (columns) hasColumns = true;
      return;
    }
    if (!columns || cells.every((cell) => /^:?-+:?$/.test(cell))) return;
    const firstLink = [...scan.prose[index].matchAll(INLINE_LINK)]
      .map((link) => resolveLink(DECISION_INDEX, stripAngles(link[1])))
      .find((resolved) => resolved.path && resolved.path.startsWith(DECISIONS_DIR)
        && RECORD_FILE.test(resolved.path.slice(DECISIONS_DIR.length)));
    if (!firstLink) return;
    if (rows.has(firstLink.path)) {
      duplicates.push({ record: firstLink.path, line: index + 1 });
      return;
    }
    const raw = scan.lines[index];
    const rawCells = tableCells(raw);
    let status;
    let current;
    if ("combined" in columns) {
      [status, current] = (rawCells[columns.combined] ?? "").split("/").map((part) => part.trim());
    } else {
      status = rawCells[columns.status];
      current = rawCells[columns.current];
    }
    rows.set(firstLink.path, { line: index + 1, status, current });
  });
  return { rows, hasColumns, duplicates };
}

function hygieneScope(context) {
  const scope = new Set(context.currentDocs);
  for (const repoPath of context.universe) {
    if (repoPath.startsWith("openspec/") && /\.(?:md|json|ya?ml)$/.test(repoPath)) scope.add(repoPath);
  }
  return [...scope].sort();
}

function checkHygiene(context, diagnostics) {
  for (const file of hygieneScope(context)) {
    const text = textOf(context, file);
    if (text === null) continue;
    for (const finding of findMachineLocalPaths(text)) {
      diagnostics.push({ file, line: finding.line, rule: RULES.localPaths, message: finding.message });
    }
    for (const finding of findSecrets(text, { markdown: file.endsWith(".md") })) {
      diagnostics.push({ file, line: finding.line, rule: RULES.secrets, message: finding.message });
    }
  }
}

// ---------------------------------------------------------------------------
// Entry points

/** Runs every rule and returns sorted diagnostics, filtered to `paths` prefixes when given. */
export function runDocsCheck(root = process.cwd(), { paths = [], spawn = spawnSync } = {}) {
  const context = buildContext(root, { spawn });
  const diagnostics = [];
  checkLinks(context, diagnostics);
  checkHeadings(context, diagnostics);
  checkBasenames(context, diagnostics);
  checkPaths(context, diagnostics);
  checkCommands(context, diagnostics);
  checkRetired(context, diagnostics);
  checkDecisionRecords(context, diagnostics);
  checkHygiene(context, diagnostics);

  const filtered = paths.length === 0
    ? diagnostics
    : diagnostics.filter((diagnostic) => paths.some((prefix) => diagnostic.file.startsWith(prefix)));
  return filtered.sort((a, b) => compareCodeUnits(a.file, b.file) || a.line - b.line || compareCodeUnits(a.rule, b.rule));
}

function compareCodeUnits(a, b) {
  if (a < b) return -1;
  return a > b ? 1 : 0;
}

export function parseArgs(argv) {
  const paths = [];
  for (let index = 0; index < argv.length; index += 1) {
    if (argv[index] === "--paths") {
      const before = paths.length;
      while (index + 1 < argv.length && !argv[index + 1].startsWith("--")) {
        paths.push(argv[index + 1].replace(/^\.\//, ""));
        index += 1;
      }
      if (paths.length === before) throw new Error("--paths needs at least one repository-relative prefix");
      continue;
    }
    throw new Error(`unknown argument "${argv[index]}"`);
  }
  return { paths };
}

export function formatDiagnostic(diagnostic) {
  return `${diagnostic.file}:${diagnostic.line}: [${diagnostic.rule}] ${diagnostic.message}`;
}

function isMainModule() {
  return process.argv[1] && import.meta.url === pathToFileURL(path.resolve(process.argv[1])).href;
}

if (isMainModule()) {
  try {
    const { paths } = parseArgs(process.argv.slice(2));
    const diagnostics = runDocsCheck(process.cwd(), { paths });
    if (diagnostics.length === 0) {
      console.log("Documentation checks passed.");
    } else {
      for (const diagnostic of diagnostics) console.error(formatDiagnostic(diagnostic));
      const counts = new Map();
      for (const diagnostic of diagnostics) counts.set(diagnostic.rule, (counts.get(diagnostic.rule) || 0) + 1);
      const summary = [...counts].sort(([a], [b]) => compareCodeUnits(a, b)).map(([rule, count]) => `${rule}: ${count}`).join(", ");
      console.error(`Documentation checks failed: ${diagnostics.length} violation(s) (${summary}).`);
      process.exitCode = 1;
    }
  } catch (error) {
    console.error(`Documentation check failed: ${error.message}`);
    process.exitCode = 2;
  }
}
