#!/usr/bin/env node
// The maintained staple and milestone-deck coverage tracking tool ("Maintained Staple And Milestone
// Deck Coverage Tracking" in openspec/specs/mtg-rules-capabilities/spec.md). Promoted unchanged from
// the archived analyze-rules-engine-architecture analysis; scripts/rules-coverage/README.md has the
// method and the refresh procedures. Node built-ins only. Every path argument defaults to the
// committed files: the data under --data (default scripts/rules-coverage/data) and the committed
// catalog seed.
//
// Exit codes: 0 success, 1 refusal or stale output, 2 usage error, 3 seed or seed manifest digest
// differs from its pin (seed-mismatch).

import { createReadStream, readFileSync, writeFileSync } from "node:fs";
import { createGunzip } from "node:zlib";
import { createHash } from "node:crypto";
import { join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const NONLAND_CUT = 260;
const LAND_CUT = 40;
const SAMPLE_NONLAND = 100;
const SAMPLE_LANDS = 20;
const SAMPLE_ROCKS = 30;
const SAMPLE_COMMANDERS = 50;
const COLOR_ORDER = "WUBRG";

// ---------- small utilities ----------

// A refused input or a stale output: exit 1. A usage error: exit 2. A seed mismatch: exit 3.
class Refusal extends Error {}
class UsageError extends Error {}
class SeedMismatch extends Error {}

const REPOSITORY_ROOT = fileURLToPath(new URL("../..", import.meta.url));
const SEED_DEFAULTS = {
  seed: "src/catalog-seed/mtg/default_cards_seed.json.gz",
  manifest: "src/catalog-seed/mtg/default_cards_seed_manifest.json",
};
const DATA_FILES = {
  inputs: "inputs.json",
  support: "staple-support.json",
  taxonomy: "capability-taxonomy.json",
  map: "staple-capability-map.json",
  decks: "milestone-decks.json",
  "deck-support": "deck-support.json",
  "deck-map": "deck-capability-map.json",
};
const OUTPUT_FILES = { staples: "staple-coverage.json", decks: "deck-milestones.json" };
// The modes that read the committed data, and the data file each writes when --out is omitted.
const DATA_MODES = {
  rank: OUTPUT_FILES.staples,
  deck: OUTPUT_FILES.decks,
  check: null,
  "deck-support": DATA_FILES["deck-support"],
  "deck-reseed": DATA_FILES.decks,
  pin: null,
};

function parseArgs(argv) {
  const [mode, ...rest] = argv;
  const args = { mode };
  for (let i = 0; i < rest.length; i += 2) {
    const key = rest[i];
    if (!key.startsWith("--") || i + 1 >= rest.length) throw new UsageError(`bad argument near ${key}`);
    args[key.slice(2)] = rest[i + 1];
  }
  return args;
}

// Fills every omitted path: the seed and manifest for all modes, and the data files, the data
// directory, and the default output for the modes that read the committed data.
function withDefaults(args) {
  const out = { ...args };
  for (const [key, path] of Object.entries(SEED_DEFAULTS)) out[key] ??= join(REPOSITORY_ROOT, path);
  if (args.mode in DATA_MODES) {
    out.data = args.data ? resolve(args.data) : join(REPOSITORY_ROOT, "scripts/rules-coverage/data");
    for (const [key, file] of Object.entries(DATA_FILES)) out[key] ??= join(out.data, file);
    if (DATA_MODES[args.mode]) out.out ??= join(out.data, DATA_MODES[args.mode]);
  }
  return out;
}

function need(args, ...keys) {
  for (const key of keys) if (!args[key]) throw new UsageError(`missing --${key}`);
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

// A reversible print's top-level name joins its face names (usually "X // X"), and it has no
// top-level type line or Oracle ID; the card's facts come from its other prints.
const REVERSIBLE_LAYOUT = "reversible_card";

// Loads the Commander-legal, ranked, non-basic universe keyed by Oracle ID (design Decision 6).
async function loadUniverse(seedPath) {
  const byOracle = new Map();
  let prints = 0;
  let disagreements = 0;
  for await (const card of streamCards(seedPath)) {
    prints++;
    if (card.layout === REVERSIBLE_LAYOUT) continue;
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
      const entry = unsupported.get(c.oracleId);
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
  writeFileSync(
    args.out,
    stableStringify({
      variant: args.variant,
      coverageSha256: sha256File(args.coverage),
      capabilityVersion: report.versions?.capabilities ?? null,
      staples,
    }),
  );
}

// The commander-catalog coverage report (`report_type` "commander_catalog_coverage") lists every
// unsupported Commander-legal card in `unsupported_cards`, keyed by Oracle ID, with its
// requirement codes. A card absent from that list is supported.
function unsupportedIndex(report) {
  if (report.report_type !== "commander_catalog_coverage" || !Array.isArray(report.unsupported_cards))
    throw new Refusal("refusing: not a commander catalog coverage report");
  const index = new Map();
  for (const card of report.unsupported_cards) {
    if (index.has(card.oracle_card_id)) throw new Refusal(`refusing: report repeats ${card.oracle_card_id}`);
    index.set(card.oracle_card_id, new Set((card.requirements ?? []).map((r) => r.code)));
  }
  return index;
}

// ---------- rank ----------

const CURVE_POINTS = [50, 100, 150, 200, 250, 300];

function checkDigest(label, path, expected) {
  const actual = sha256File(path);
  if (!expected) throw new Refusal(`refusing: inputs.json pins no digest for ${label}`);
  if (actual === expected) return;
  if (label === "seed" || label === "seed manifest")
    throw new SeedMismatch(
      `seed-mismatch: ${label} digest ${actual} differs from pinned ${expected}; re-pin and regenerate (scripts/rules-coverage/README.md, Seed Refresh)`,
    );
  throw new Refusal(`refusing: ${label} digest ${actual} differs from pinned ${expected}`);
}

// Every mode that reads pinned inputs checks the seed and its manifest before any other pin, so a
// replaced seed is always reported as a seed mismatch.
function checkSeedPins(args, inputs) {
  checkDigest("seed", args.seed, inputs.seed?.sha256);
  checkDigest("seed manifest", args.manifest, inputs.seed?.manifestSha256);
}

function checkTaxonomy(taxonomy) {
  const byId = new Map();
  for (const c of taxonomy.capabilities) {
    if (byId.has(c.id)) throw new Error(`taxonomy: duplicate ${c.id}`);
    byId.set(c.id, c);
  }
  for (const c of taxonomy.capabilities)
    for (const p of c.prerequisites) if (!byId.has(p)) throw new Error(`taxonomy: ${c.id} needs unknown ${p}`);
  const state = new Map();
  const visit = (id, trail) => {
    if (state.get(id) === 2) return;
    if (state.get(id) === 1) throw new Error(`taxonomy: prerequisite cycle ${[...trail, id].join(" -> ")}`);
    state.set(id, 1);
    for (const p of byId.get(id).prerequisites) visit(p, [...trail, id]);
    state.set(id, 2);
  };
  for (const c of taxonomy.capabilities) visit(c.id, []);
  return byId;
}

// Greedy ranking of design Decision 8. `weight` maps an Oracle ID to its gain weight and
// `effortOf` maps a capability to its effort in this run.
function rankRun(staples, byId, effortOf, weight, initialDone = null) {
  const done = new Set(initialDone ?? [...byId.values()].filter((c) => c.present).map((c) => c.id));
  const closure = (ids) => {
    const out = new Set();
    const add = (id) => {
      if (done.has(id) || out.has(id)) return;
      out.add(id);
      for (const p of byId.get(id).prerequisites) add(p);
    };
    for (const id of ids) add(id);
    return [...out].sort(ordinal);
  };
  const unlocked = new Set();
  const refresh = () => {
    const fresh = [];
    for (const s of staples) if (!unlocked.has(s.oracleId) && s.requires.every((id) => done.has(id))) fresh.push(s);
    for (const s of fresh) unlocked.add(s.oracleId);
    return fresh;
  };
  const initial = refresh();
  const steps = [];
  let cumulativeCost = 0;
  let cumulativeGain = initial.reduce((sum, s) => sum + weight(s.oracleId), 0);
  for (;;) {
    if (unlocked.size === staples.length) break;
    const seen = new Map();
    for (const c of byId.values()) if (!done.has(c.id)) seen.set(closure([c.id]).join(" "), null);
    for (const s of staples) if (!unlocked.has(s.oracleId)) {
      const members = closure(s.requires);
      if (members.length) seen.set(members.join(" "), null);
    }
    let best = null;
    for (const key of seen.keys()) {
      const members = key.split(" ");
      const memberSet = new Set(members);
      const cost = members.reduce((sum, id) => sum + effortOf(byId.get(id)), 0);
      let gain = 0;
      let count = 0;
      for (const s of staples) {
        if (unlocked.has(s.oracleId)) continue;
        if (s.requires.every((id) => done.has(id) || memberSet.has(id))) {
          gain += weight(s.oracleId);
          count++;
        }
      }
      if (count === 0) continue;
      const better =
        !best ||
        gain * best.cost > best.gain * cost ||
        (gain * best.cost === best.gain * cost && (cost < best.cost || (cost === best.cost && ordinal(key, best.key) < 0)));
      if (better) best = { key, members, cost, gain };
    }
    if (!best) break;
    for (const id of best.members) done.add(id);
    const fresh = refresh();
    cumulativeCost += best.cost;
    cumulativeGain += best.gain;
    steps.push({
      step: steps.length + 1,
      members: best.members,
      cost: best.cost,
      cumulativeCost,
      gain: round(best.gain),
      cumulativeGain: round(cumulativeGain),
      staplesUnlocked: fresh.map((s) => s.name).sort(ordinal),
      cumulativeStaples: unlocked.size,
    });
  }
  const unreachable = staples.filter((s) => !unlocked.has(s.oracleId)).map((s) => s.name).sort(ordinal);
  const remaining = [...byId.values()]
    .filter((c) => !done.has(c.id))
    .map((c) => ({ id: c.id, closureCost: closure([c.id]).reduce((sum, id) => sum + effortOf(byId.get(id)), 0) }))
    .sort((a, b) => a.closureCost - b.closureCost || ordinal(a.id, b.id));
  return { readyAtStart: initial.length, steps, unreachable, remainingWithoutGain: remaining };
}

function curveOf(run) {
  return CURVE_POINTS.map((target) => {
    if (run.readyAtStart >= target) return { staples: target, step: 0, cumulativeCost: 0 };
    const step = run.steps.find((s) => s.cumulativeStaples >= target);
    return { staples: target, step: step ? step.step : null, cumulativeCost: step ? step.cumulativeCost : null };
  });
}

// Computes the staple ranking. Answers its output text and the state `deck` builds on.
async function rankCore(args) {
  need(args, "inputs", "seed", "manifest", "support", "taxonomy", "map");
  const inputs = JSON.parse(readFileSync(args.inputs, "utf8"));
  checkSeedPins(args, inputs);
  checkDigest("staple support extract", args.support, inputs.digests?.stapleSupport);
  checkDigest("capability taxonomy", args.taxonomy, inputs.digests?.capabilityTaxonomy);
  checkDigest("staple capability map", args.map, inputs.digests?.stapleCapabilityMap);
  if (!inputs.acceptedVariant) throw new Refusal("refusing to rank: no accepted variant in inputs.json");

  const { cards } = await loadUniverse(args.seed);
  const { shares } = identityShares(cards);
  const { nonland, lands } = stapleList(orderVariant(cards, inputs.acceptedVariant, shares));
  const list = [...nonland.map((c, i) => [c, "nonland", i + 1]), ...lands.map((c, i) => [c, "land", i + 1])];
  const listIds = list.map(([c]) => c.oracleId);

  const support = JSON.parse(readFileSync(args.support, "utf8"));
  if (support.variant !== inputs.acceptedVariant) throw new Error("support extract was made for another variant");
  if (support.coverageSha256 !== inputs.coverageReport?.sha256 || support.capabilityVersion !== inputs.coverageReport?.capabilityVersion)
    throw new Error("support extract was made from another coverage report than inputs.json records");
  const supportIds = support.staples.map((s) => s.oracleId);
  if (supportIds.join() !== listIds.join()) throw new Error("support extract does not match the staple list");
  const supported = new Map(support.staples.map((s) => [s.oracleId, s.supported]));

  const taxonomy = JSON.parse(readFileSync(args.taxonomy, "utf8"));
  const byId = checkTaxonomy(taxonomy);

  const map = JSON.parse(readFileSync(args.map, "utf8"));
  const mapIds = map.staples.map((s) => s.oracleId);
  if (new Set(mapIds).size !== mapIds.length) throw new Error("staple capability map repeats an Oracle ID");
  if ([...mapIds].sort(ordinal).join() !== [...listIds].sort(ordinal).join())
    throw new Error("staple capability map's Oracle IDs differ from the staple list");
  const mapById = new Map(map.staples.map((s) => [s.oracleId, s]));
  for (const s of map.staples) {
    for (const id of s.requires) if (!byId.has(id)) throw new Error(`map: ${s.name} needs unknown ${id}`);
    if (s.supported !== supported.get(s.oracleId)) throw new Error(`map: ${s.name} support differs from the extract`);
    if (s.supported && s.requires.length) throw new Error(`map: supported ${s.name} lists requirements`);
    // Canonical form (D7 "Method"): only absent capabilities, and none that another listed one already needs.
    const above = new Set();
    const walk = (id) => {
      for (const p of byId.get(id).prerequisites) if (!above.has(p)) {
        above.add(p);
        walk(p);
      }
    };
    for (const id of s.requires) walk(id);
    for (const id of s.requires) {
      if (byId.get(id).present) throw new Error(`map: ${s.name} lists present ${id}; D5 lists absent capabilities only`);
      if (above.has(id)) throw new Error(`map: ${s.name} lists ${id}, which another listed capability already needs`);
    }
    if ([...s.requires].sort(ordinal).join() !== s.requires.join()) throw new Error(`map: ${s.name} requirements are not sorted`);
  }

  const staples = list.map(([c, group, position]) => ({
    oracleId: c.oracleId,
    name: c.name,
    group,
    position,
    gameChanger: c.gameChanger,
    supported: mapById.get(c.oracleId).supported,
    requires: [...mapById.get(c.oracleId).requires].sort(ordinal),
  }));
  const unit = () => 1;
  const positionWeight = new Map(staples.map((s) => [s.oracleId, 1 / Math.log2(1 + s.position)]));
  const effort = (c) => (c.present ? 0 : c.effort);
  const doubled = (c) => (c.present ? 0 : c.kind === "framework" ? 2 * c.effort : c.effort);

  const runs = {
    unweighted: rankRun(staples, byId, effort, unit),
    rankWeighted: rankRun(staples, byId, effort, (id) => positionWeight.get(id)),
    doubledFrameworks: rankRun(staples, byId, doubled, unit),
  };
  const stepOf = new Map();
  for (const step of runs.unweighted.steps) for (const name of step.staplesUnlocked) stepOf.set(name, step.step);
  const ready = (s) => s.requires.every((id) => byId.get(id).present);
  // Demand counts each staple once for every absent capability in its prerequisite closure, so a
  // framework is credited with every staple that cannot be played without it.
  const absentClosure = (ids) => {
    const out = new Set();
    const add = (id) => {
      if (byId.get(id).present || out.has(id)) return;
      out.add(id);
      for (const p of byId.get(id).prerequisites) add(p);
    };
    for (const id of ids) add(id);
    return out;
  };
  const demand = new Map();
  for (const s of staples) for (const id of absentClosure(s.requires)) demand.set(id, (demand.get(id) ?? 0) + 1);

  const out = {
    inputs: {
      acceptedVariant: inputs.acceptedVariant,
      seedSha256: inputs.seed.sha256,
      seedManifestSha256: inputs.seed.manifestSha256,
      stapleSupportSha256: inputs.digests.stapleSupport,
      capabilityTaxonomySha256: inputs.digests.capabilityTaxonomy,
      stapleCapabilityMapSha256: inputs.digests.stapleCapabilityMap,
    },
    staples: { total: staples.length, nonland: nonland.length, lands: lands.length },
    today: {
      supported: staples.filter((s) => s.supported).length,
      capabilityReadyButUnsupported: staples.filter((s) => !s.supported && ready(s)).map((s) => s.name).sort(ordinal),
    },
    demandByCapability: [...demand.entries()]
      .map(([id, staplesNeeding]) => ({ id, staplesNeeding }))
      .sort((a, b) => b.staplesNeeding - a.staplesNeeding || ordinal(a.id, b.id)),
    curve: Object.fromEntries(Object.entries(runs).map(([name, run]) => [name, curveOf(run)])),
    gameChangers: staples
      .filter((s) => s.gameChanger)
      .map((s) => ({ name: s.name, group: s.group, position: s.position, supported: s.supported, unlockedAtStep: s.supported || ready(s) ? 0 : stepOf.get(s.name) ?? null })),
    runs,
  };
  return { text: stableStringify(out), state: { staples, byId, effort, runs, mapById } };
}

async function rank(args) {
  need(args, "out");
  writeFileSync(args.out, (await rankCore(args)).text);
}

// ---------- deck-extract ----------

// Seed layouts that are never cards a deck can hold (design Decision 16).
const NON_DECK_LAYOUTS = new Set(["token", "double_faced_token", "art_series", "emblem", "planar", "scheme", "vanguard"]);

// Every deck-eligible seed card by Oracle ID: not a token-like layout, and Commander legality
// "legal" or "banned". Basic lands and unranked cards are included.
async function loadDeckCards(seedPath) {
  const byOracle = new Map();
  for await (const card of streamCards(seedPath)) {
    if (NON_DECK_LAYOUTS.has(card.layout) || card.layout === REVERSIBLE_LAYOUT) continue;
    const legality = card.legalities?.commander;
    if (legality !== "legal" && legality !== "banned") continue;
    const oracleId = card.oracle_id ?? card.card_faces?.[0]?.oracle_id;
    if (!oracleId || byOracle.has(oracleId)) continue;
    byOracle.set(oracleId, {
      oracleId,
      name: card.name,
      faceNames: (card.card_faces ?? []).map((f) => f.name),
      legality,
      identity: identityKey(card.color_identity),
      commanderCandidate: isCommanderCandidate(card),
    });
  }
  return byOracle;
}

async function deckExtract(args) {
  need(args, "inputs", "seed", "coverage", "decklist", "decks", "out-decks", "out-support");
  const inputs = JSON.parse(readFileSync(args.inputs, "utf8"));
  checkDigest("seed", args.seed, inputs.seed?.sha256);
  checkDigest("coverage report", args.coverage, inputs.coverageReport?.sha256);
  checkDigest("MTGJSON deck index", args.decklist, inputs.precons?.deckList?.sha256);
  const deckPaths = args.decks.split(",");
  const pinned = inputs.precons?.decks ?? [];
  if (pinned.length !== deckPaths.length) throw new Refusal("refusing: the deck files differ in number from inputs.json");
  deckPaths.forEach((path, i) => checkDigest(`deck file ${pinned[i].fileName}`, path, pinned[i].sha256));

  const report = JSON.parse(readFileSync(args.coverage, "utf8"));
  const seedCards = await loadDeckCards(args.seed);
  const index = JSON.parse(readFileSync(args.decklist, "utf8")).data;

  const decks = [];
  const identities = new Set();
  deckPaths.forEach((path, i) => {
    const data = JSON.parse(readFileSync(path, "utf8")).data;
    const fileName = pinned[i].fileName;
    const listed = index.find((d) => d.fileName === fileName);
    if (!listed || listed.name !== data.name || listed.code !== data.code) throw new Refusal(`refusing: ${fileName} is not in the deck index as named`);
    const counts = new Map();
    const unresolved = [];
    const resolve = (card) => {
      const oracleId = card.identifiers?.scryfallOracleId;
      const seed = oracleId && seedCards.get(oracleId);
      if (!seed) return unresolved.push({ name: card.name, reason: "no deck-eligible seed card has this Oracle ID" }), null;
      if (seed.name !== card.name && !seed.faceNames.includes(card.name))
        return unresolved.push({ name: card.name, reason: `name differs from the seed's ${seed.name}` }), null;
      counts.set(oracleId, (counts.get(oracleId) ?? 0) + card.count);
      return seed;
    };
    const commanders = data.commander.map(resolve).filter(Boolean);
    for (const card of data.mainBoard) resolve(card);
    const total = [...data.commander, ...data.mainBoard].reduce((sum, c) => sum + c.count, 0);
    const { problems, identity } = deckRuleProblems(fileName, total, commanders, counts, seedCards, identities);
    if (problems.length) throw new Refusal(problems[0]);
    decks.push({
      deckId: i + 1,
      product: data.code,
      name: data.name,
      mtgjsonFile: fileName,
      mtgjsonSha256: pinned[i].sha256,
      commanders: commanders.map((c) => ({ oracleId: c.oracleId, name: c.name })),
      identity,
      cards: [...counts.entries()].map(([oracleId, count]) => ({ oracleId, name: seedCards.get(oracleId).name, count })).sort((a, b) => ordinal(a.oracleId, b.oracleId)),
      unresolved,
    });
  });

  writeFileSync(args["out-decks"], stableStringify({ mtgjsonDeckListSha256: inputs.precons.deckList.sha256, seedSha256: inputs.seed.sha256, decks }));
  writeFileSync(args["out-support"], stableStringify(deckSupportExtract(decks, seedCards, report, inputs.coverageReport.sha256)));
}

// The rules every milestone deck must pass (design Decision 16): 100 cards, a single commander that
// current deck construction accepts, no banned card, and a color identity no other deck has.
// Answers the broken rules in that order, and the deck's identity (null without a single commander).
function deckRuleProblems(label, total, commanders, counts, seedCards, identities) {
  const problems = [];
  if (total !== 100) problems.push(`refusing: ${label} holds ${total} cards, not 100`);
  if (commanders.length !== 1 || !commanders[0].commanderCandidate)
    problems.push(`refusing: ${label} needs a single commander that current deck construction accepts`);
  const banned = [...counts.keys()].filter((id) => seedCards.get(id).legality === "banned").map((id) => `${seedCards.get(id).name} (${id})`);
  if (banned.length) problems.push(`refusing: ${label} holds banned cards ${banned.join(", ")}`);
  const identity = commanders.length === 1 ? commanders[0].identity : null;
  if (identity !== null) {
    if (identities.has(identity)) problems.push(`refusing: ${label} repeats color identity ${identity || "C"}`);
    identities.add(identity);
  }
  return { problems, identity };
}

// The deck support extract: one entry per distinct deck Oracle ID, supported, unsupported with the
// report's codes, or not in the report with its seed legality. `deck-extract` and `deck-support`
// both write it through this function.
function deckSupportExtract(decks, seedCards, report, coverageSha256) {
  const unsupported = unsupportedIndex(report);
  const support = new Map();
  for (const deck of decks)
    for (const card of deck.cards) {
      if (support.has(card.oracleId)) continue;
      const seed = seedCards.get(card.oracleId);
      if (!seed) throw new Refusal(`refusing: deck card ${card.name} (${card.oracleId}) is not a deck-eligible card of the seed`);
      const codes = unsupported.get(card.oracleId);
      support.set(
        card.oracleId,
        seed.legality !== "legal"
          ? { oracleId: card.oracleId, name: card.name, status: "not-in-report", seedLegality: seed.legality }
          : codes
            ? { oracleId: card.oracleId, name: card.name, status: "unsupported", requirementCodes: [...codes].sort() }
            : { oracleId: card.oracleId, name: card.name, status: "supported" },
      );
    }
  return {
    coverageSha256,
    capabilityVersion: report.versions?.capabilities ?? null,
    cards: [...support.values()].sort((a, b) => ordinal(a.oracleId, b.oracleId)),
  };
}

// ---------- deck-support and deck-reseed ----------

// Rebuilds the deck support extract from the committed milestone decks and a fresh coverage
// report, without the MTGJSON files.
async function deckSupport(args) {
  need(args, "inputs", "seed", "manifest", "decks", "coverage", "out");
  const inputs = JSON.parse(readFileSync(args.inputs, "utf8"));
  checkSeedPins(args, inputs);
  checkDigest("milestone decks", args.decks, inputs.digests?.milestoneDecks);
  const decks = JSON.parse(readFileSync(args.decks, "utf8"));
  if (decks.seedSha256 !== inputs.seed.sha256)
    throw new Refusal("refusing: milestone decks were resolved against another seed; run deck-reseed first");
  const report = JSON.parse(readFileSync(args.coverage, "utf8"));
  const seedCards = await loadDeckCards(args.seed);
  writeFileSync(args.out, stableStringify(deckSupportExtract(decks.decks, seedCards, report, sha256File(args.coverage))));
}

// Re-resolves the committed milestone decks against the current seed, without the MTGJSON files.
// It reruns the deck rules, rewrites the seed digest, each identity, and each name, and keeps every
// other field. A card that no longer resolves, or a deck that breaks a rule, is a deck swap: it
// refuses, lists every problem, and writes nothing.
async function deckReseed(args) {
  need(args, "inputs", "seed", "manifest", "decks", "out");
  const inputs = JSON.parse(readFileSync(args.inputs, "utf8"));
  checkSeedPins(args, inputs);
  checkDigest("milestone decks", args.decks, inputs.digests?.milestoneDecks);
  const file = JSON.parse(readFileSync(args.decks, "utf8"));
  const seedCards = await loadDeckCards(args.seed);
  const problems = [];
  const identities = new Set();
  const decks = file.decks.map((d) => {
    const label = `deck ${d.deckId} (${d.name})`;
    const unique = new Map([...d.commanders, ...d.cards].map((c) => [c.oracleId, c]));
    const missing = [...unique.values()].filter((c) => !seedCards.has(c.oracleId));
    for (const c of missing) problems.push(`refusing: ${label}: ${c.name} (${c.oracleId}) no longer resolves to a deck-eligible seed card`);
    if (missing.length) return d;
    const counts = new Map(d.cards.map((c) => [c.oracleId, c.count]));
    const total = d.cards.reduce((sum, c) => sum + c.count, 0);
    const commanders = d.commanders.map((c) => seedCards.get(c.oracleId));
    const checked = deckRuleProblems(label, total, commanders, counts, seedCards, identities);
    problems.push(...checked.problems);
    return {
      ...d,
      identity: checked.identity,
      commanders: d.commanders.map((c) => ({ oracleId: c.oracleId, name: seedCards.get(c.oracleId).name })),
      cards: d.cards.map((c) => ({ ...c, name: seedCards.get(c.oracleId).name })),
    };
  });
  if (problems.length) throw new Refusal(problems.join("\n"));
  writeFileSync(args.out, stableStringify({ ...file, seedSha256: inputs.seed.sha256, decks }));
}

// ---------- deck ----------

// Checks one map entry against D2 and the canonical form of D5 (see `rank`).
function checkCanonical(label, entry, byId) {
  const above = new Set();
  const walk = (id) => {
    for (const p of byId.get(id).prerequisites) if (!above.has(p)) {
      above.add(p);
      walk(p);
    }
  };
  for (const id of entry.requires) if (!byId.has(id)) throw new Error(`${label}: ${entry.name} needs unknown ${id}`);
  for (const id of entry.requires) walk(id);
  for (const id of entry.requires) {
    if (byId.get(id).present) throw new Error(`${label}: ${entry.name} lists present ${id}`);
    if (above.has(id)) throw new Error(`${label}: ${entry.name} lists ${id}, which another listed capability already needs`);
  }
  if ([...entry.requires].sort(ordinal).join() !== entry.requires.join()) throw new Error(`${label}: ${entry.name} requirements are not sorted`);
}

// Computes the deck milestones from one ranking pass. Answers both outputs' text.
async function deckCore(args) {
  need(args, "inputs", "seed", "manifest", "support", "taxonomy", "map", "decks", "deck-support", "deck-map");
  const inputs = JSON.parse(readFileSync(args.inputs, "utf8"));
  checkSeedPins(args, inputs);
  checkDigest("milestone decks", args.decks, inputs.digests?.milestoneDecks);
  checkDigest("deck support extract", args["deck-support"], inputs.digests?.deckSupport);
  checkDigest("deck capability map", args["deck-map"], inputs.digests?.deckCapabilityMap);
  const ranked = await rankCore(args);
  const { staples, byId, effort, runs, mapById } = ranked.state;

  const decks = JSON.parse(readFileSync(args.decks, "utf8"));
  if (decks.seedSha256 !== inputs.seed.sha256) throw new Error("milestone decks were resolved against another seed");
  const deckSupport = JSON.parse(readFileSync(args["deck-support"], "utf8"));
  if (deckSupport.coverageSha256 !== inputs.coverageReport.sha256 || deckSupport.capabilityVersion !== inputs.coverageReport.capabilityVersion)
    throw new Error("deck support extract was made from another coverage report than inputs.json records");
  const deckMap = JSON.parse(readFileSync(args["deck-map"], "utf8"));

  const deckIds = new Set(decks.decks.flatMap((d) => d.cards.map((c) => c.oracleId)));
  const status = new Map(deckSupport.cards.map((c) => [c.oracleId, c]));
  if ([...status.keys()].sort(ordinal).join() !== [...deckIds].sort(ordinal).join())
    throw new Error("deck support extract does not cover exactly the deck cards");
  for (const d of decks.decks) if (d.unresolved.length) throw new Error(`deck ${d.deckId} has unresolved cards`);

  // Coverage in a fixed order: staples take D5, other supported cards the extract, the rest the deck map.
  const requires = new Map();
  const expectedMap = [];
  for (const id of [...deckIds].sort(ordinal)) {
    const s = status.get(id);
    if (s.status === "not-in-report") throw new Error(`deck card ${s.name} is not Commander-legal`);
    const staple = mapById.get(id);
    if (staple) {
      if (staple.supported !== (s.status === "supported")) throw new Error(`deck card ${s.name}: D5 support differs from the deck extract`);
      requires.set(id, staple.supported ? null : staple.requires);
    } else if (s.status === "supported") requires.set(id, null);
    else expectedMap.push(id);
  }
  const mapIds = deckMap.cards.map((c) => c.oracleId);
  if (new Set(mapIds).size !== mapIds.length) throw new Error("deck capability map repeats an Oracle ID");
  if ([...mapIds].sort(ordinal).join() !== expectedMap.join())
    throw new Error("deck capability map does not hold exactly the unsupported deck cards that are not staples");
  for (const c of deckMap.cards) {
    if (c.supported) throw new Error(`deck map: ${c.name} is marked supported`);
    checkCanonical("deck map", c, byId);
    requires.set(c.oracleId, c.requires);
  }

  const present = new Set([...byId.values()].filter((c) => c.present).map((c) => c.id));
  const closureOf = (ids, done) => {
    const out = new Set();
    const add = (id) => {
      if (done.has(id) || out.has(id)) return;
      out.add(id);
      for (const p of byId.get(id).prerequisites) add(p);
    };
    for (const id of ids) add(id);
    return [...out].sort(ordinal);
  };
  const points = (ids) => ids.reduce((sum, id) => sum + effort(byId.get(id)), 0);
  const deckNeeds = (d) => [...new Set(d.cards.flatMap((c) => requires.get(c.oracleId) ?? []))].sort(ordinal);

  const perDeck = decks.decks.map((d) => {
    const unsupported = d.cards.filter((c) => requires.get(c.oracleId) !== null);
    const ready = unsupported.filter((c) => closureOf(requires.get(c.oracleId), present).length === 0);
    const closure = closureOf(deckNeeds(d), present);
    return {
      deckId: d.deckId,
      name: d.name,
      commander: d.commanders.map((c) => c.name).join(" + "),
      distinctCards: d.cards.length,
      supportedToday: d.cards.length - unsupported.length,
      capabilityReady: ready.length,
      blocked: unsupported.length - ready.length,
      cardsToAuthor: unsupported.length,
      absentClosure: closure,
      pointsToPlayable: points(closure),
    };
  });

  // Staple order: D7's unweighted steps, then the deck-only capabilities by the same greedy
  // procedure with gain counted as distinct deck cards unlocked.
  const stapleSteps = runs.unweighted.steps.map((s) => ({ members: s.members, cost: s.cost, source: "D7" }));
  const afterD7 = new Set(present);
  for (const s of stapleSteps) for (const id of s.members) afterD7.add(id);
  const deckItems = [...requires.entries()]
    .filter(([, req]) => req !== null)
    .map(([oracleId, req]) => ({ oracleId, name: status.get(oracleId).name, requires: req }));
  const tail = rankRun(deckItems, byId, effort, () => 1, afterD7);
  const sequence = [...stapleSteps, ...tail.steps.map((s) => ({ members: s.members, cost: s.cost, source: "deck-only" }))];
  const stepOfCapability = new Map();
  let running = 0;
  const cumulative = sequence.map((s, i) => {
    running += s.cost;
    for (const id of s.members) stepOfCapability.set(id, i + 1);
    return running;
  });
  const stapleOrder = perDeck.map((d) => {
    const step = d.absentClosure.reduce((max, id) => Math.max(max, stepOfCapability.get(id) ?? Infinity), 0);
    return {
      deckId: d.deckId,
      completingStep: Number.isFinite(step) ? step : null,
      completingStepSource: Number.isFinite(step) && step > 0 ? sequence[step - 1].source : null,
      cumulativePoints: Number.isFinite(step) ? (step === 0 ? 0 : cumulative[step - 1]) : null,
      cardsToAuthor: d.cardsToAuthor,
    };
  });

  // Deck-first order: complete the deck with the cheapest remaining closure; ties go to more
  // staples unlocked, then to the lower deck ID.
  const unlockedStaples = (done) => staples.filter((s) => s.requires.every((id) => done.has(id))).length;
  const done = new Set(present);
  const remaining = [...decks.decks];
  const deckFirst = [];
  let deckFirstPoints = 0;
  while (remaining.length) {
    const scored = remaining.map((d) => {
      const members = closureOf(deckNeeds(d), done);
      const next = new Set([...done, ...members]);
      return { d, members, cost: points(members), staples: unlockedStaples(next) };
    });
    scored.sort((a, b) => a.cost - b.cost || b.staples - a.staples || a.d.deckId - b.d.deckId);
    const pick = scored[0];
    for (const id of pick.members) done.add(id);
    deckFirstPoints += pick.cost;
    deckFirst.push({ deckId: pick.d.deckId, members: pick.members, cost: pick.cost, cumulativePoints: deckFirstPoints, cumulativeStaples: pick.staples });
    remaining.splice(remaining.indexOf(pick.d), 1);
  }

  // Staples unlocked under the staple order at the points where each deck completes there.
  const staplesAtStep = (step) => {
    const at = new Set(present);
    for (const s of sequence.slice(0, step)) for (const id of s.members) at.add(id);
    return unlockedStaples(at);
  };
  for (const o of stapleOrder) o.cumulativeStaples = o.completingStep === null ? null : staplesAtStep(o.completingStep);

  const out = {
    inputs: {
      milestoneDecksSha256: inputs.digests.milestoneDecks,
      deckSupportSha256: inputs.digests.deckSupport,
      deckCapabilityMapSha256: inputs.digests.deckCapabilityMap,
      capabilityTaxonomySha256: inputs.digests.capabilityTaxonomy,
      stapleCapabilityMapSha256: inputs.digests.stapleCapabilityMap,
    },
    staplesSupportedToday: staples.filter((s) => s.supported).length,
    decks: perDeck,
    stapleOrder: { d7Steps: stapleSteps.length, deckOnlySteps: tail.steps, decks: stapleOrder, unreachableDeckCards: tail.unreachable },
    deckFirstOrder: deckFirst,
  };
  return { staplesText: ranked.text, decksText: stableStringify(out) };
}

async function deck(args) {
  need(args, "out");
  writeFileSync(args.out, (await deckCore(args)).decksText);
}

// ---------- check and pin ----------

// Regenerates both outputs in memory, from one pass over the seed, and compares their bytes with
// the committed files in the data directory. Writes nothing.
async function check(args) {
  const { staplesText, decksText } = await deckCore(args);
  let stale = 0;
  for (const [file, text] of [[OUTPUT_FILES.staples, staplesText], [OUTPUT_FILES.decks, decksText]]) {
    const path = join(args.data, file);
    let committed = null;
    try {
      committed = readFileSync(path, "utf8");
    } catch {
      // A missing output is stale.
    }
    if (committed !== text) {
      console.error(`stale: ${path} differs from its regenerated bytes`);
      stale++;
    }
  }
  if (stale) throw new Refusal(`check: ${stale} output(s) stale; rerun rank and deck (scripts/rules-coverage/README.md)`);
  console.log(`check: ${OUTPUT_FILES.staples} and ${OUTPUT_FILES.decks} regenerate byte-identically`);
}

// Rewrites the digests in inputs.json from the files on disk: the seed and its manifest (with the
// manifest's counts and dates), the six data inputs, and, with --coverage, the report's digest and
// capability version. Every other field is kept. Unchanged files leave inputs.json byte-identical.
async function pin(args) {
  need(args, "inputs", "seed", "manifest", ...Object.keys(DATA_FILES));
  const before = readFileSync(args.inputs, "utf8");
  const inputs = JSON.parse(before);
  const manifest = JSON.parse(readFileSync(args.manifest, "utf8"));
  const absent = ["generated_at", "source_updated_at", "oracle_count", "print_count"].filter((field) => manifest[field] === undefined);
  if (absent.length) throw new Refusal(`refusing: the seed manifest lacks ${absent.join(", ")}`);
  inputs.seed = {
    ...inputs.seed,
    sha256: sha256File(args.seed),
    manifestSha256: sha256File(args.manifest),
    generatedAt: manifest.generated_at,
    sourceUpdatedAt: manifest.source_updated_at,
    oracleCount: manifest.oracle_count,
    printCount: manifest.print_count,
  };
  inputs.digests = {
    ...inputs.digests,
    capabilityTaxonomy: sha256File(args.taxonomy),
    deckCapabilityMap: sha256File(args["deck-map"]),
    deckSupport: sha256File(args["deck-support"]),
    milestoneDecks: sha256File(args.decks),
    stapleCapabilityMap: sha256File(args.map),
    stapleSupport: sha256File(args.support),
  };
  if (args.coverage) {
    const report = JSON.parse(readFileSync(args.coverage, "utf8"));
    if (report.report_type !== "commander_catalog_coverage") throw new Refusal("refusing: not a commander catalog coverage report");
    inputs.coverageReport = { ...inputs.coverageReport, sha256: sha256File(args.coverage), capabilityVersion: report.versions?.capabilities ?? null };
  }
  const after = stableStringify(inputs);
  if (after === before) {
    console.log("pin: inputs.json unchanged");
    return;
  }
  writeFileSync(args.inputs, after);
  console.log("pin: inputs.json updated; update the coverage report's descriptive fields by hand (README, Refreshing)");
}

// ---------- main ----------

const USAGE = [
  "usage: node scripts/rules-coverage/staple-coverage.mjs <mode> [--name value ...]",
  "  Omitted paths default to the committed files: --data <dir> (scripts/rules-coverage/data) and the committed seed.",
  "  check         regenerate both outputs in memory and compare them with the committed files",
  "  rank          [--out <staple-coverage.json>]",
  "  deck          [--out <deck-milestones.json>]",
  "  deck-support  --coverage <report.json> [--out <deck-support.json>]",
  "  deck-reseed   [--out <milestone-decks.json>]",
  "  pin           [--coverage <report.json>]",
  "  extract       --variant V1|V2 --coverage <report.json> --out <staple-support.json>",
  "  deck-extract  --inputs <inputs.json> --coverage <report.json> --decklist <DeckList.json>",
  "                --decks <deck1.json,...> --out-decks <milestone-decks.json> --out-support <deck-support.json>",
  "  gate          [--sample <sample.txt>] --out <result.json>",
  "  Path arguments of the data modes: --inputs --seed --manifest --support --taxonomy --map --decks --deck-support --deck-map",
].join("\n");

const modes = { gate, extract, rank, "deck-extract": deckExtract, deck, check, "deck-support": deckSupport, "deck-reseed": deckReseed, pin };
try {
  const parsed = parseArgs(process.argv.slice(2));
  if (!modes[parsed.mode]) throw new UsageError(USAGE);
  await modes[parsed.mode](withDefaults(parsed));
} catch (error) {
  // Refusals print their message; an unexpected failure keeps its stack.
  const known = error instanceof Refusal || error instanceof UsageError || error instanceof SeedMismatch || error?.constructor === Error;
  console.error(known ? error.message : error?.stack ?? String(error));
  process.exitCode = error instanceof SeedMismatch ? 3 : error instanceof UsageError ? 2 : 1;
}
