#!/usr/bin/env node
// Evidence tooling for the analyze-rules-engine-architecture change (design Decisions 5, 6, and 8).
// Node built-ins only. Every path is an argument. Not wired into package.json or CI.
//
//   node staple-coverage.mjs gate    --seed <seed.json.gz> [--sample <sample.txt>] --out <result.json>
//   node staple-coverage.mjs extract --seed <seed.json.gz> --variant V1|V2 --coverage <report.json> --out <staple-support.json>
//   node staple-coverage.mjs rank    --inputs <inputs.json> --seed <seed.json.gz> --support <staple-support.json>
//                                    --taxonomy <capability-taxonomy.json> --map <staple-capability-map.json> --out <staple-coverage.json>

import { createReadStream, readFileSync, writeFileSync } from "node:fs";
import { createGunzip } from "node:zlib";
import { createHash } from "node:crypto";

const NONLAND_CUT = 260;
const LAND_CUT = 40;
const SAMPLE_NONLAND = 100;
const SAMPLE_LANDS = 20;
const SAMPLE_ROCKS = 30;
const SAMPLE_COMMANDERS = 50;
const COLOR_ORDER = "WUBRG";

// ---------- small utilities ----------

function parseArgs(argv) {
  const [mode, ...rest] = argv;
  const args = { mode };
  for (let i = 0; i < rest.length; i += 2) {
    const key = rest[i];
    if (!key.startsWith("--") || i + 1 >= rest.length) throw new Error(`bad argument near ${key}`);
    args[key.slice(2)] = rest[i + 1];
  }
  return args;
}

function need(args, ...keys) {
  for (const key of keys) if (!args[key]) throw new Error(`missing --${key}`);
}

function sha256File(path) {
  return createHash("sha256").update(readFileSync(path)).digest("hex");
}

// Deterministic JSON: object keys sorted by code unit, two-space indent, LF, trailing newline.
function stableStringify(value) {
  const sort = (v) => {
    if (Array.isArray(v)) return v.map(sort);
    if (v && typeof v === "object") {
      const out = {};
      for (const key of Object.keys(v).sort()) out[key] = sort(v[key]);
      return out;
    }
    return v;
  };
  return `${JSON.stringify(sort(value), null, 2)}\n`;
}

function round(x, digits = 4) {
  return x === null ? null : Number(x.toFixed(digits));
}

const ordinal = (a, b) => (a < b ? -1 : a > b ? 1 : 0);

// ---------- streaming seed reader ----------

// The decompressed seed is longer than Node's maximum string length, so the top-level JSON array
// is split into elements by tracking depth and string escapes, and each card is parsed alone.
async function* streamCards(seedPath) {
  const stream = createReadStream(seedPath).pipe(createGunzip());
  stream.setEncoding("utf8");
  let depth = 0;
  let inString = false;
  let escaped = false;
  let parts = [];
  let start = -1;
  for await (const chunk of stream) {
    start = depth >= 2 ? 0 : -1;
    for (let i = 0; i < chunk.length; i++) {
      const c = chunk[i];
      if (inString) {
        if (escaped) escaped = false;
        else if (c === "\\") escaped = true;
        else if (c === '"') inString = false;
        continue;
      }
      if (c === '"') inString = true;
      else if (c === "{" || c === "[") {
        depth++;
        if (depth === 2) start = i;
      } else if (c === "}" || c === "]") {
        depth--;
        if (depth === 1) {
          parts.push(chunk.slice(start, i + 1));
          yield JSON.parse(parts.join(""));
          parts = [];
          start = -1;
        }
      }
    }
    if (depth >= 2 && start >= 0) parts.push(chunk.slice(start));
  }
  if (depth !== 0) throw new Error("seed ended inside a value");
}

const frontType = (typeLine) => (typeLine ?? "").split(" // ")[0];
const isBasicLand = (typeLine) => /\bBasic\b/.test(typeLine ?? "") && /\bLand\b/.test(typeLine ?? "");
const isLand = (typeLine) => /\bLand\b/.test(frontType(typeLine));
const identityKey = (colors) => COLOR_ORDER.split("").filter((c) => (colors ?? []).includes(c)).join("");

function allOracleText(card) {
  const texts = [card.oracle_text ?? ""];
  for (const face of card.card_faces ?? []) texts.push(face.oracle_text ?? "");
  return texts.join("\n");
}

function isCommanderCandidate(card) {
  const front = frontType(card.type_line);
  if (/\bLegendary\b/.test(front) && /\bCreature\b/.test(front)) return true;
  return /can be your commander/i.test(allOracleText(card));
}

// Loads the Commander-legal, ranked, non-basic universe keyed by Oracle ID (design Decision 6).
async function loadUniverse(seedPath) {
  const byOracle = new Map();
  let prints = 0;
  let disagreements = 0;
  for await (const card of streamCards(seedPath)) {
    prints++;
    if (card.legalities?.commander !== "legal") continue;
    if (typeof card.edhrec_rank !== "number") continue;
    if (isBasicLand(card.type_line)) continue;
    const oracleId = card.oracle_id ?? card.card_faces?.[0]?.oracle_id;
    if (!oracleId) continue;
    const existing = byOracle.get(oracleId);
    if (existing) {
      if (existing.rank !== card.edhrec_rank) disagreements++;
      if (card.edhrec_rank < existing.rank) existing.rank = card.edhrec_rank;
      existing.gameChanger ||= card.game_changer === true;
      continue;
    }
    byOracle.set(oracleId, {
      oracleId,
      name: card.name,
      typeLine: card.type_line ?? "",
      identity: identityKey(card.color_identity),
      rank: card.edhrec_rank,
      gameChanger: card.game_changer === true,
      land: isLand(card.type_line),
      commander: isCommanderCandidate(card),
    });
  }
  return { cards: [...byOracle.values()], prints, disagreements };
}

// ---------- variants ----------

function subsetOf(inner, outer) {
  for (const c of inner) if (!outer.includes(c)) return false;
  return true;
}

function identityShares(cards) {
  const commanders = cards.filter((c) => c.commander);
  const total = commanders.reduce((sum, c) => sum + 1 / c.rank, 0);
  const shares = {};
  const identities = [];
  for (let mask = 0; mask < 32; mask++) {
    identities.push(COLOR_ORDER.split("").filter((_, i) => mask & (1 << i)).join(""));
  }
  for (const identity of identities) {
    const weight = commanders.filter((c) => subsetOf(identity, c.identity)).reduce((sum, c) => sum + 1 / c.rank, 0);
    shares[identity === "" ? "C" : identity] = weight / total;
  }
  return { shares, commanderCount: commanders.length };
}

function orderVariant(cards, variant, shares) {
  const list = [...cards];
  if (variant === "V1") {
    list.sort((a, b) => a.rank - b.rank || ordinal(a.oracleId, b.oracleId));
  } else if (variant === "V2") {
    const score = (c) => 1 / c.rank / shares[c.identity === "" ? "C" : c.identity];
    list.sort((a, b) => score(b) - score(a) || a.rank - b.rank || ordinal(a.oracleId, b.oracleId));
  } else {
    throw new Error(`unknown variant ${variant}`);
  }
  return list;
}

function stapleList(ordered) {
  const nonland = ordered.filter((c) => !c.land).slice(0, NONLAND_CUT);
  const lands = ordered.filter((c) => c.land).slice(0, LAND_CUT);
  return { nonland, lands };
}

// ---------- gate statistics ----------

function averageRanks(values) {
  const order = values.map((v, i) => [v, i]).sort((a, b) => a[0] - b[0]);
  const ranks = new Array(values.length);
  for (let i = 0; i < order.length; ) {
    let j = i;
    while (j + 1 < order.length && order[j + 1][0] === order[i][0]) j++;
    const avg = (i + j) / 2 + 1;
    for (let k = i; k <= j; k++) ranks[order[k][1]] = avg;
    i = j + 1;
  }
  return ranks;
}

function spearman(xs, ys) {
  if (xs.length < 3) return null;
  const rx = averageRanks(xs);
  const ry = averageRanks(ys);
  const mean = (v) => v.reduce((s, x) => s + x, 0) / v.length;
  const mx = mean(rx);
  const my = mean(ry);
  let num = 0;
  let dx = 0;
  let dy = 0;
  for (let i = 0; i < rx.length; i++) {
    num += (rx[i] - mx) * (ry[i] - my);
    dx += (rx[i] - mx) ** 2;
    dy += (ry[i] - my) ** 2;
  }
  return dx === 0 || dy === 0 ? null : num / Math.sqrt(dx * dy);
}

// Sample layout (design Decision 5): one section per page, a "## <URL>" header line, then
// "position<TAB>name<TAB>figures" rows. Blank lines and lines starting with "#" are skipped.
function parseSample(path) {
  const sections = new Map();
  let current = null;
  for (const raw of readFileSync(path, "utf8").split("\n")) {
    const line = raw.replace(/\r$/, "");
    if (line.startsWith("## ")) {
      current = line.slice(3).trim();
      sections.set(current, []);
      continue;
    }
    if (!line.trim() || line.startsWith("#")) continue;
    if (!current) throw new Error("sample row before any section header");
    const [position, name, figures = ""] = line.split("\t");
    const pos = Number(position);
    if (!Number.isInteger(pos) || !name) throw new Error(`bad sample row: ${line}`);
    sections.get(current).push({ position: pos, name: name.trim(), figures: figures.trim() });
  }
  return sections;
}

function sectionFor(sections, suffix) {
  for (const [url, rows] of sections) {
    const path = url.replace(/^https?:\/\/(www\.)?edhrec\.com/, "").replace(/\/$/, "");
    if (path === suffix) return { url, rows };
  }
  return null;
}

function nameIndex(cards) {
  const index = new Map();
  const key = (s) => s.normalize("NFC").toLowerCase().replace(/\s+/g, " ").trim();
  for (const card of cards) {
    index.set(key(card.name), card);
    // Index every face name too: page-text extraction can list a double-faced card under either face.
    for (const face of card.name.split(" // ")) if (!index.has(key(face))) index.set(key(face), card);
  }
  return (name) => index.get(key(name)) ?? null;
}

const BASIC_LAND_NAMES = new Set(["plains", "island", "swamp", "mountain", "forest", "wastes"]);
const isBasicName = (name) => BASIC_LAND_NAMES.has(name.normalize("NFC").toLowerCase().replace(/^snow-covered /, "").trim());

// Resolve sample rows to cards and keep the first row per card, so a double-faced card that the page
// text split into two rows counts once. Unmatched rows are kept.
function resolveRows(rows, lookup) {
  const seen = new Set();
  const out = [];
  for (const r of rows) {
    const card = lookup(r.name);
    if (card) {
      if (seen.has(card.oracleId)) continue;
      seen.add(card.oracleId);
    }
    out.push({ ...r, card });
  }
  return out;
}

function measureVariant(ordered, sample, lookup) {
  const { nonland, lands } = stapleList(ordered);
  const nonlandPos = new Map(ordered.filter((c) => !c.land).map((c, i) => [c.oracleId, i + 1]));
  const landPos = new Map(lands.map((c, i) => [c.oracleId, i + 1]));
  const inNonlandCut = new Set(nonland.map((c) => c.oracleId));
  const top100 = new Set(nonland.slice(0, 100).map((c) => c.oracleId));

  const capped = (card) => {
    const p = card ? nonlandPos.get(card.oracleId) : undefined;
    return p !== undefined && p <= NONLAND_CUT ? p : NONLAND_CUT + 1;
  };

  const result = {};

  // Main nonland sample from /top.
  if (sample.top) {
    const rows = resolveRows(sample.top.rows, lookup)
      .filter((r) => !(r.card && r.card.land) && !(r.card === null && isBasicName(r.name)))
      .slice(0, SAMPLE_NONLAND);
    const hits = rows.filter((r) => r.card && inNonlandCut.has(r.card.oracleId)).length;
    const xs = rows.map((_, i) => i + 1);
    const ys = rows.map((r) => capped(r.card));
    const inTop100 = rows.filter((r) => r.card && top100.has(r.card.oracleId)).length;
    const sampleIds = new Set(rows.filter((r) => r.card).map((r) => r.card.oracleId));
    const top100InSample = [...top100].filter((id) => sampleIds.has(id)).length;
    result.nonland = {
      sampleSize: rows.length,
      recall: round(hits / rows.length),
      spearman: round(spearman(xs, ys)),
      overlapSampleInVariantTop100: rows.length === 100 ? round(inTop100 / 100) : null,
      overlapVariantTop100InSample: rows.length === 100 ? round(top100InSample / 100) : null,
      missed: rows.filter((r) => !(r.card && inNonlandCut.has(r.card.oracleId))).map((r) => ({
        edhrecPosition: rows.indexOf(r) + 1,
        name: r.name,
        variantNonlandPosition: r.card ? nonlandPos.get(r.card.oracleId) ?? null : null,
      })),
    };
  }

  if (sample.lands) {
    // Basic lands are outside the universe by design; any other unmatched row counts as a miss.
    const rows = resolveRows(sample.lands.rows, lookup)
      .filter((r) => (r.card ? r.card.land : !isBasicName(r.name)))
      .slice(0, SAMPLE_LANDS);
    const hits = rows.filter((r) => r.card && landPos.has(r.card.oracleId)).length;
    result.lands = { sampleSize: rows.length, recall: rows.length ? round(hits / rows.length) : null };
  }

  if (sample.rocks) {
    const rows = resolveRows(sample.rocks.rows, lookup).slice(0, SAMPLE_ROCKS);
    const hits = rows.filter((r) => r.card && inNonlandCut.has(r.card.oracleId)).length;
    result.manaRocks = {
      sampleSize: rows.length,
      recall: rows.length ? round(hits / rows.length) : null,
      spearman: round(spearman(rows.map((_, i) => i + 1), rows.map((r) => capped(r.card)))),
    };
  }

  const pass =
    result.nonland !== undefined &&
    result.lands !== undefined &&
    result.nonland.recall >= 0.9 &&
    result.nonland.spearman !== null &&
    result.nonland.spearman >= 0.5 &&
    result.lands.recall !== null &&
    result.lands.recall >= 0.9;
  result.pass = pass;
  return result;
}

async function gate(args) {
  need(args, "seed", "out");
  const { cards, prints, disagreements } = await loadUniverse(args.seed);
  const { shares, commanderCount } = identityShares(cards);
  const variants = { V1: orderVariant(cards, "V1", shares), V2: orderVariant(cards, "V2", shares) };
  const out = {
    seed: { sha256: sha256File(args.seed), prints },
    universe: {
      cards: cards.length,
      nonland: cards.filter((c) => !c.land).length,
      lands: cards.filter((c) => c.land).length,
      commanders: commanderCount,
      printRankDisagreements: disagreements,
      gameChangers: cards.filter((c) => c.gameChanger).length,
    },
    identityShares: Object.fromEntries(Object.entries(shares).map(([k, v]) => [k, round(v, 6)])),
    variantHeads: Object.fromEntries(
      Object.entries(variants).map(([name, list]) => {
        const { nonland, lands } = stapleList(list);
        return [name, { nonlandTop10: nonland.slice(0, 10).map((c) => c.name), landTop5: lands.slice(0, 5).map((c) => c.name) }];
      }),
    ),
  };
  if (args.sample) {
    const sections = parseSample(args.sample);
    const sample = {
      top: sectionFor(sections, "/top"),
      lands: sectionFor(sections, "/lands"),
      rocks: sectionFor(sections, "/mana-rocks"),
      commanders: sectionFor(sections, "/commanders"),
    };
    const lookup = nameIndex(cards);
    out.sample = {
      sha256: sha256File(args.sample),
      sections: [...sections.entries()].map(([url, rows]) => ({ url, rows: rows.length })),
      unmatched: [...sections.values()].flat().filter((r) => !lookup(r.name)).map((r) => r.name),
    };
    out.measures = Object.fromEntries(Object.entries(variants).map(([name, list]) => [name, measureVariant(list, sample, lookup)]));
    if (sample.commanders) {
      const entries = resolveRows(sample.commanders.rows.slice(0, SAMPLE_COMMANDERS), lookup);
      const rows = entries.filter((r) => r.card);
      out.commanderDiagnostic = {
        sampleRows: sample.commanders.rows.slice(0, SAMPLE_COMMANDERS).length,
        distinctEntries: entries.length,
        rankedInSeed: rows.length,
        spearman: round(spearman(rows.map((r) => r.position), rows.map((r) => r.card.rank))),
      };
    }
  }
  writeFileSync(args.out, stableStringify(out));
}

// ---------- extract ----------

async function extract(args) {
  need(args, "seed", "variant", "coverage", "out");
  const { cards } = await loadUniverse(args.seed);
  const { shares } = identityShares(cards);
  const { nonland, lands } = stapleList(orderVariant(cards, args.variant, shares));
  const report = JSON.parse(readFileSync(args.coverage, "utf8"));
  const unsupported = unsupportedIndex(report);
  const staples = [...nonland.map((c, i) => [c, "nonland", i + 1]), ...lands.map((c, i) => [c, "land", i + 1])].map(
    ([c, group, position]) => {
      const entry = unsupported.get(c.oracleId) ?? unsupported.get(c.name);
      return {
        oracleId: c.oracleId,
        name: c.name,
        group,
        position,
        seedRank: c.rank,
        gameChanger: c.gameChanger,
        supported: entry === undefined,
        requirementCodes: entry ? [...entry].sort() : [],
      };
    },
  );
  writeFileSync(args.out, stableStringify({ variant: args.variant, coverageSha256: sha256File(args.coverage), staples }));
}

// The catalog coverage report lists unsupported cards inside its requirement groups. Index them by
// Oracle ID and by name, collecting the requirement codes of every group a card appears in.
function unsupportedIndex(report) {
  const index = new Map();
  const add = (key, code) => {
    if (!key) return;
    if (!index.has(key)) index.set(key, new Set());
    if (code) index.get(key).add(code);
  };
  const visit = (node, code) => {
    if (Array.isArray(node)) return node.forEach((n) => visit(n, code));
    if (!node || typeof node !== "object") return;
    const nextCode = typeof node.code === "string" ? node.code : code;
    const id = node.oracleId ?? node.oracle_id ?? node.cardId ?? node.card_id;
    const looksLikeCard = typeof node.name === "string" && (id || node.supportStatus || node.support_status);
    if (looksLikeCard) {
      add(id, nextCode);
      add(node.name, nextCode);
    }
    for (const value of Object.values(node)) visit(value, nextCode);
  };
  visit(report.unsupported ?? report.unsupportedCards ?? report.unsupported_cards ?? [], null);
  visit(report.groups ?? report.requirementGroups ?? report.requirement_groups ?? [], null);
  return index;
}

// ---------- main ----------

const args = parseArgs(process.argv.slice(2));
const modes = { gate, extract };
if (!modes[args.mode]) {
  console.error(
    [
      "usage:",
      "  node staple-coverage.mjs gate    --seed <seed.json.gz> [--sample <sample.txt>] --out <result.json>",
      "  node staple-coverage.mjs extract --seed <seed.json.gz> --variant V1|V2 --coverage <report.json> --out <staple-support.json>",
      "  (rank mode is added in section 6)",
    ].join("\n"),
  );
  process.exit(2);
}
await modes[args.mode](args);
