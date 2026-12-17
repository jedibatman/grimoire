import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { createHash } from "node:crypto";
import { chmodSync, cpSync, existsSync, mkdirSync, mkdtempSync, readdirSync, readFileSync, rmSync, statSync, writeFileSync } from "node:fs";
import path from "node:path";
import { after, describe, mock, test } from "node:test";
import { fileURLToPath } from "node:url";

import { checkSymbolImages, isSingleDark, RUN_HINT, sizeSvg, SymbolImageError, writeSymbolImages } from "./symbol-images.mjs";

const SCRIPT = fileURLToPath(new URL("./symbol-images.mjs", import.meta.url));
const FIXTURE = fileURLToPath(new URL("./fixtures/symbol-images", import.meta.url));
const FIXTURE_SEED = path.join(FIXTURE, "seed");
const FIXTURE_SVG = path.join(FIXTURE, "svg");
const REPOSITORY_ROOT = fileURLToPath(new URL("../..", import.meta.url));
const BUILD = path.join(REPOSITORY_ROOT, "src/ios/Build");

// The scratch folders live in the Git-ignored src/ios/Build, on the repository's volume,
// so the script's renames stay on one volume as they do in a real run. Each workspace has
// its own staging folder; no test touches the repository's symbol-images-staging.
mkdirSync(BUILD, { recursive: true });
const scratch = mkdtempSync(path.join(BUILD, "symbol-images-test-"));
after(() => rmSync(scratch, { recursive: true, force: true }));
let folders = 0;
function folder(name) {
  folders += 1;
  return path.join(scratch, `${folders}-${name}`);
}

const CARD = (stem) => `https://svgs.scryfall.io/card-symbols/${stem}.svg`;
const WU = CARD("WU");
const HALF = CARD("HALF");
const MILLION = CARD("1000000");
const M10 = "https://svgs.scryfall.io/sets/m10.svg?1796014800";
const XYZ_PROMOS = "https://svgs.scryfall.io/sets/xyz.svg?100"; // pxyz, first by set code
const XYZ = "https://svgs.scryfall.io/sets/xyz.svg?200";

const body = (name) => readFileSync(path.join(FIXTURE_SVG, name));
// A valid body padded with spaces to exactly `bytes` bytes.
function paddedBody(bytes) {
  const head = '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1 1">';
  const tail = "</svg>\n";
  return Buffer.from(head + " ".repeat(bytes - head.length - tail.length) + tail);
}
const sha256 = (bytes) => createHash("sha256").update(bytes).digest("hex");

// The fixture's served bodies by URL; `xyz` answers under either version.
function routes(overrides = {}) {
  return {
    [WU]: body("WU.svg"),
    [HALF]: body("HALF.svg"),
    [MILLION]: body("1000000.svg"),
    [M10]: body("m10.svg"),
    [XYZ_PROMOS]: body("xyz.svg"),
    [XYZ]: body("xyz.svg"),
    ...overrides,
  };
}

// An injected fetch and sleep that record, in one list, each request (with its options
// and how many were in flight when it started) and each sleep.
function fakeNetwork(table = routes()) {
  const events = [];
  let inFlight = 0;
  async function fetch(url, init) {
    inFlight += 1;
    events.push({ type: "fetch", url, init, inFlight });
    try {
      await Promise.resolve();
      const answer = table[url];
      if (answer === undefined) return new Response("missing", { status: 404 });
      if (typeof answer === "function") return await answer(url, init);
      return new Response(answer, { status: 200 });
    } finally {
      inFlight -= 1;
    }
  }
  async function sleep(ms) {
    events.push({ type: "sleep", ms });
  }
  return { fetch, sleep, events, requests: () => events.filter((event) => event.type === "fetch") };
}

// A fresh asset folder, lock path, and staging folder beside a copy of the fixture seed.
function workspace() {
  const root = folder("workspace");
  const seedDir = path.join(root, "seed");
  cpSync(FIXTURE_SEED, seedDir, { recursive: true });
  return {
    root,
    seedDir,
    assetDir: path.join(root, "Symbols.xcassets"),
    lockPath: path.join(root, "symbol-images.lock.json"),
    stagingDir: path.join(root, "staging"),
  };
}

async function written(overrides = {}) {
  const paths = workspace();
  const network = fakeNetwork(routes(overrides));
  await writeSymbolImages({ ...paths, fetch: network.fetch, sleep: network.sleep });
  return { ...paths, network };
}

// Every file under a folder, by relative path, with its bytes and modification time.
function snapshot(paths) {
  const files = {};
  function walk(directory, prefix) {
    if (!existsSync(directory)) return;
    for (const entry of readdirSync(directory, { withFileTypes: true }).sort((a, b) => (a.name < b.name ? -1 : 1))) {
      const full = path.join(directory, entry.name);
      const relative = prefix ? `${prefix}/${entry.name}` : entry.name;
      if (entry.isDirectory()) walk(full, relative);
      else files[relative] = { bytes: readFileSync(full).toString("base64"), mtime: statSync(full).mtimeMs };
    }
  }
  walk(paths.assetDir, "assets");
  if (existsSync(paths.lockPath)) {
    files.lock = { bytes: readFileSync(paths.lockPath).toString("base64"), mtime: statSync(paths.lockPath).mtimeMs };
  }
  return files;
}

const ROOT_CONTENTS = `{
  "info": {
    "author": "xcode",
    "version": 1
  }
}
`;
const NAMESPACE_CONTENTS = `{
  "info": {
    "author": "xcode",
    "version": 1
  },
  "properties": {
    "provides-namespace": true
  }
}
`;
function imageSetContents(stem, intent) {
  return `{
  "images": [
    {
      "filename": "${stem}.svg",
      "idiom": "universal"
    }
  ],
  "info": {
    "author": "xcode",
    "version": 1
  },
  "properties": {
    "preserves-vector-representation": true,
    "template-rendering-intent": "${intent}"
  }
}
`;
}

// The sized files the fixture must produce, byte for byte.
const SIZED = {
  "CardSymbols/1000000":
    '<svg width="32" height="17.143" viewBox="0 0 28 15" xmlns="http://www.w3.org/2000/svg"><rect width="28" height="15" rx="7"/></svg>\n',
  "CardSymbols/HALF":
    '<?xml version="1.0" encoding="UTF-8"?>\n<svg width="32" height="32" xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 100"><path d="M50 0a50 50 0 0 0 0 100z"/></svg>\n',
  "CardSymbols/WU":
    '<svg width="32" height="32" xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 100"><circle fill="#ccc" cx="50" cy="50" r="50"/></svg>\n',
  "SetIcons/m10":
    '<svg width="32" height="32" xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1024 1024"><path d="M0 0h1024v1024H0z"/></svg>\n',
  "SetIcons/xyz":
    '<svg width="32" height="32" xmlns="http://www.w3.org/2000/svg"\n  viewBox="0,0,32,32"><path d="M0 16L16 0L32 16L16 32z"/></svg>\n',
};
const SOURCES = {
  "CardSymbols/1000000": [MILLION, "1000000.svg"],
  "CardSymbols/HALF": [HALF, "HALF.svg"],
  "CardSymbols/WU": [WU, "WU.svg"],
  "SetIcons/m10": [M10, "m10.svg"],
  "SetIcons/xyz": [XYZ_PROMOS, "xyz.svg"],
};

function expectedLock(seedDir) {
  const seedHash = (name) => sha256(readFileSync(path.join(seedDir, name)));
  const images = Object.keys(SIZED)
    .map(
      (asset) => `    {
      "asset": "${asset}",
      "source": "${SOURCES[asset][0]}",
      "source_sha256": "${sha256(body(SOURCES[asset][1]))}",
      "sha256": "${sha256(Buffer.from(SIZED[asset]))}",
      "bytes": ${Buffer.byteLength(SIZED[asset])}
    }`,
    )
    .join(",\n");
  return `{
  "version": 1,
  "seed": {
    "symbology_seed.json": "${seedHash("symbology_seed.json")}",
    "sets_seed.json": "${seedHash("sets_seed.json")}"
  },
  "images": [
${images}
  ]
}
`;
}

function readSeed(seedDir, name) {
  return JSON.parse(readFileSync(path.join(seedDir, name), "utf8"));
}
function writeSeed(seedDir, name, value) {
  writeFileSync(path.join(seedDir, name), `${JSON.stringify(value, null, 2)}\n`);
}

describe("writeSymbolImages", () => {
  test("writes the asset catalog layout, the natural sizes, and the lock, byte for byte", async () => {
    const paths = await written();
    const { assetDir, lockPath, seedDir } = paths;
    const files = {};
    (function walk(directory, prefix) {
      for (const entry of readdirSync(directory, { withFileTypes: true })) {
        const relative = prefix ? `${prefix}/${entry.name}` : entry.name;
        if (entry.isDirectory()) walk(path.join(directory, entry.name), relative);
        else files[relative] = readFileSync(path.join(directory, entry.name), "utf8");
      }
    })(assetDir, "");
    const expected = {
      "Contents.json": ROOT_CONTENTS,
      "CardSymbols/Contents.json": NAMESPACE_CONTENTS,
      "SetIcons/Contents.json": NAMESPACE_CONTENTS,
    };
    for (const [asset, sized] of Object.entries(SIZED)) {
      const [namespace, stem] = asset.split("/");
      expected[`${namespace}/${stem}.imageset/${stem}.svg`] = sized;
      expected[`${namespace}/${stem}.imageset/Contents.json`] = imageSetContents(stem, namespace === "SetIcons" ? "template" : "original");
    }
    assert.deepEqual(files, expected);
    assert.equal(readFileSync(lockPath, "utf8"), expectedLock(seedDir));
    assert.equal(existsSync(paths.stagingDir), false);
  });

  test("a second run makes no request and changes no byte", async () => {
    const paths = await written();
    const before = snapshot(paths);
    const network = fakeNetwork();
    const summary = await writeSymbolImages({ ...paths, fetch: network.fetch, sleep: network.sleep });
    assert.equal(network.events.length, 0);
    assert.equal(summary.changed, false);
    assert.deepEqual(snapshot(paths), before);
  });

  test("--force requests every file again", async () => {
    const paths = await written();
    const network = fakeNetwork();
    await writeSymbolImages({ ...paths, fetch: network.fetch, sleep: network.sleep, force: true });
    assert.deepEqual(network.requests().map((event) => event.url).sort(), [MILLION, HALF, WU, M10, XYZ_PROMOS].sort());
  });

  test("sets that share one icon get one image, sourced from the first set by code", async () => {
    const { assetDir, lockPath, network } = await written();
    assert.deepEqual(readdirSync(path.join(assetDir, "SetIcons")).sort(), ["Contents.json", "m10.imageset", "xyz.imageset"]);
    const lock = JSON.parse(readFileSync(lockPath, "utf8"));
    assert.equal(lock.images.find((image) => image.asset === "SetIcons/xyz").source, XYZ_PROMOS);
    assert.equal(network.requests().filter((event) => event.url.includes("/sets/xyz.svg")).length, 1);
  });

  test("requests one file at a time, at least 100 ms apart, with the two headers, no redirect, and a timeout", async () => {
    const { network } = await written();
    const { events } = network;
    assert.equal(network.requests().length, 5);
    assert.equal(events[0].type, "fetch");
    for (let index = 1; index < events.length; index += 1) {
      if (events[index].type === "fetch") {
        assert.equal(events[index - 1].type, "sleep", `request ${index} did not wait`);
        assert.ok(events[index - 1].ms >= 100);
      }
    }
    for (const request of network.requests()) {
      assert.equal(request.inFlight, 1);
      const headers = new Headers(request.init.headers);
      assert.equal(headers.get("user-agent"), "Grimoire-Scripts/1.0");
      assert.equal(headers.get("accept"), "image/svg+xml");
      assert.equal(request.init.redirect, "error");
      assert.ok(request.init.signal instanceof AbortSignal);
    }
  });

  test("removes an image the seed no longer names", async () => {
    const paths = await written();
    writeSeed(
      paths.seedDir,
      "symbology_seed.json",
      readSeed(paths.seedDir, "symbology_seed.json").filter((symbol) => symbol.symbol !== "{½}"),
    );
    const network = fakeNetwork();
    await writeSymbolImages({ ...paths, fetch: network.fetch, sleep: network.sleep });
    assert.equal(network.events.length, 0);
    assert.equal(existsSync(path.join(paths.assetDir, "CardSymbols/HALF.imageset")), false);
    const lock = JSON.parse(readFileSync(paths.lockPath, "utf8"));
    assert.deepEqual(
      lock.images.map((image) => image.asset),
      ["CardSymbols/1000000", "CardSymbols/WU", "SetIcons/m10", "SetIcons/xyz"],
    );
    assert.deepEqual(checkSymbolImages(paths), []);
  });

  describe("a failure names the file and changes nothing", () => {
    // Runs with `change` applied to a written workspace and asserts the run fails naming
    // `named`, and that the asset folders and lock are as they were.
    async function assertFails({ seed, overrides = {}, force = true, named }) {
      const paths = await written();
      if (seed) seed(paths.seedDir);
      const before = snapshot(paths);
      const network = fakeNetwork(routes(overrides));
      await assert.rejects(writeSymbolImages({ ...paths, fetch: network.fetch, sleep: network.sleep, force }), (error) => {
        assert.match(error.message, new RegExp(named.replace(/[.?/]/g, "\\$&")));
        return true;
      });
      assert.deepEqual(snapshot(paths), before);
      assert.equal(existsSync(paths.stagingDir), false);
    }

    const symbolURL = (uri) => (seedDir) =>
      writeSeed(
        seedDir,
        "symbology_seed.json",
        readSeed(seedDir, "symbology_seed.json").map((symbol) => (symbol.symbol === "{W/U}" ? { ...symbol, svg_uri: uri } : symbol)),
      );
    const setURL = (uri) => (seedDir) =>
      writeSeed(
        seedDir,
        "sets_seed.json",
        readSeed(seedDir, "sets_seed.json").map((set) => (set.code === "m10" ? { ...set, icon_svg_uri: uri } : set)),
      );

    test("a URL on another host", () => assertFails({ seed: symbolURL("https://example.com/card-symbols/WU.svg"), named: "https://example.com/card-symbols/WU.svg" }));
    test("an http URL", () => assertFails({ seed: setURL("http://svgs.scryfall.io/sets/m10.svg?1"), named: "http://svgs.scryfall.io/sets/m10.svg?1" }));
    test("a card symbol URL with a query", () => assertFails({ seed: symbolURL(`${WU}?1`), named: `${WU}?1` }));
    test("a URL on another path", () => assertFails({ seed: symbolURL("https://svgs.scryfall.io/other/WU.svg"), named: "https://svgs.scryfall.io/other/WU.svg" }));
    test("a missing URL", () => assertFails({ seed: symbolURL(null), named: "{W/U}" }));
    test("a redirect", () =>
      assertFails({
        overrides: {
          [WU]: (url, init) => {
            assert.equal(init.redirect, "error");
            throw new TypeError("fetch failed: unexpected redirect");
          },
        },
        named: WU,
      }));
    test("a followed redirect", () =>
      assertFails({
        overrides: {
          [WU]: () => {
            const response = new Response(body("WU.svg"), { status: 200 });
            Object.defineProperty(response, "redirected", { value: true });
            return response;
          },
        },
        named: WU,
      }));
    test("a non-2xx status", () => assertFails({ overrides: { [M10]: () => new Response("gone", { status: 410 }) }, named: M10 }));
    test("a timeout", () =>
      assertFails({
        overrides: {
          [HALF]: () => {
            throw new DOMException("The operation was aborted due to timeout", "TimeoutError");
          },
        },
        named: HALF,
      }));
    test("a body of 65,537 bytes", () => assertFails({ overrides: { [WU]: paddedBody(65_537) }, named: "CardSymbols/WU" }));
    test("a body that goes on past 65,536 bytes is not read to its end", async () => {
      let pulls = 0;
      let cancelled = false;
      const chunk = new TextEncoder().encode(`<svg viewBox="0 0 1 1">${" ".repeat(40_000)}`);
      const endless = () =>
        new Response(
          new ReadableStream({
            pull(controller) {
              pulls += 1;
              controller.enqueue(chunk);
            },
            cancel() {
              cancelled = true;
            },
          }),
          { status: 200 },
        );
      await assertFails({ overrides: { [WU]: endless }, named: "CardSymbols/WU" });
      assert.ok(cancelled, "the body was not cancelled");
      assert.ok(pulls <= 3, `read ${pulls} chunks`);
    });
    for (const name of [
      "not-utf8.svg",
      "not-svg.svg",
      "no-viewbox.svg",
      "script.svg",
      "foreign-object.svg",
      "image.svg",
      "use.svg",
      "href.svg",
      "url-http.svg",
      "import.svg",
      "has-width.svg",
      "has-height.svg",
      "bad-viewbox.svg",
      "href-space.svg",
      "feimage.svg",
      "url-quoted.svg",
      "url-protocol-relative.svg",
      "url-entity.svg",
      "script-entity.svg",
      "onload-root.svg",
      "onclick.svg",
      "prefixed-tag.svg",
      "backslash.svg",
      "image-set.svg",
      "animate.svg",
      "set.svg",
    ]) {
      test(`a body that fails: ${name}`, () => assertFails({ overrides: { [WU]: body(name) }, named: "CardSymbols/WU" }));
    }
    test("a failure before the reused images are replaced", () => assertFails({ overrides: { [M10]: body("script.svg") }, named: "SetIcons/m10" }));

    test("a failure after CardSymbols is swapped puts everything back", { skip: process.getuid?.() === 0 }, async () => {
      const paths = await written();
      const before = snapshot(paths);
      const network = fakeNetwork(routes({ [WU]: body("WU-changed.svg"), [M10]: body("xyz.svg") }));
      // A read-only SetIcons folder cannot be moved to another folder, so the swap fails
      // at SetIcons after CardSymbols is already in place.
      const setIcons = path.join(paths.assetDir, "SetIcons");
      chmodSync(setIcons, 0o555);
      try {
        await assert.rejects(writeSymbolImages({ ...paths, fetch: network.fetch, sleep: network.sleep, force: true }), /SetIcons/);
      } finally {
        chmodSync(setIcons, 0o755);
      }
      assert.deepEqual(snapshot(paths), before);
      assert.equal(existsSync(paths.stagingDir), false);
      assert.equal(existsSync(`${paths.lockPath}.partial`), false);
    });

    test("a failure after the new folders are staged leaves the committed folders and lock unchanged", { skip: process.getuid?.() === 0 }, async () => {
      const paths = await written();
      const before = snapshot(paths);
      const network = fakeNetwork(routes({ [WU]: body("WU-changed.svg") }));
      // A read-only asset folder lets the script stage the new folders and then fails its
      // first rename, the step between staging and replacing.
      chmodSync(paths.assetDir, 0o555);
      try {
        await assert.rejects(writeSymbolImages({ ...paths, fetch: network.fetch, sleep: network.sleep, force: true }));
      } finally {
        chmodSync(paths.assetDir, 0o755);
      }
      assert.equal(network.requests().length, 5);
      assert.deepEqual(snapshot(paths), before);
      assert.equal(existsSync(paths.stagingDir), false);
    });
  });

  test("stages under its own process id and removes only staging folders whose process is gone", async () => {
    const paths = await written();
    const gone = path.join(paths.stagingDir, "4194305");
    const running = path.join(paths.stagingDir, String(process.ppid));
    mkdirSync(gone, { recursive: true });
    mkdirSync(running, { recursive: true });
    const network = fakeNetwork(routes({ [WU]: body("WU-changed.svg") }));
    await writeSymbolImages({ ...paths, fetch: network.fetch, sleep: network.sleep, force: true });
    assert.equal(existsSync(gone), false);
    assert.equal(existsSync(path.join(paths.stagingDir, String(process.pid))), false);
    assert.deepEqual(readdirSync(paths.stagingDir), [String(process.ppid)]);
  });

  test("a stray item in the asset catalog's root fails the run before any request", async () => {
    const paths = await written();
    writeFileSync(path.join(paths.assetDir, "notes.txt"), "stray\n");
    mkdirSync(path.join(paths.assetDir, "Other"));
    const before = snapshot(paths);
    const network = fakeNetwork();
    await assert.rejects(writeSymbolImages({ ...paths, fetch: network.fetch, sleep: network.sleep, force: true }), (error) => {
      assert.ok(error instanceof SymbolImageError);
      assert.match(error.message, /notes\.txt/);
      assert.match(error.message, /Other/);
      return true;
    });
    assert.equal(network.events.length, 0);
    assert.deepEqual(snapshot(paths), before);
    assert.ok(checkSymbolImages(paths).some((problem) => problem.includes("notes.txt")));
  });

  test("an empty stray folder in the asset catalog's root fails the check as it fails the run", async () => {
    const paths = await written();
    mkdirSync(path.join(paths.assetDir, "Other"));
    assert.deepEqual(
      checkSymbolImages(paths).filter((problem) => problem.includes("Other")),
      ["Other is a stray item in the asset catalog's root."],
    );
  });

  test("Finder's .DS_Store in the asset catalog's root is not a stray item", async () => {
    const paths = await written();
    writeFileSync(path.join(paths.assetDir, ".DS_Store"), "");
    const network = fakeNetwork();
    const summary = await writeSymbolImages({ ...paths, fetch: network.fetch, sleep: network.sleep });
    assert.equal(summary.changed, false);
    assert.equal(network.events.length, 0);
  });

  test("a body of exactly 65,536 bytes passes", async () => {
    const paths = await written();
    const network = fakeNetwork(routes({ [WU]: paddedBody(65_536) }));
    await writeSymbolImages({ ...paths, fetch: network.fetch, sleep: network.sleep, force: true });
    assert.deepEqual(checkSymbolImages(paths), []);
  });

  test("a request that has not answered after 30 seconds fails", async () => {
    mock.timers.enable({ apis: ["setTimeout"] });
    try {
      const paths = workspace();
      let signal;
      const network = fakeNetwork(
        routes({
          [MILLION]: (url, init) => {
            signal = init.signal;
            return new Promise((resolve, reject) => init.signal.addEventListener("abort", () => reject(init.signal.reason)));
          },
        }),
      );
      const run = writeSymbolImages({ ...paths, fetch: network.fetch, sleep: network.sleep });
      while (!signal) await new Promise((resolve) => setImmediate(resolve));
      mock.timers.tick(29_999);
      assert.equal(signal.aborted, false);
      mock.timers.tick(1);
      assert.equal(signal.aborted, true);
      await assert.rejects(run, /CardSymbols\/1000000 .*timed out after 30 seconds/);
    } finally {
      mock.timers.reset();
    }
  });

  test("each added check names what it found", () => {
    for (const [name, found] of [
      ["prefixed-tag.svg", "a prefixed element"],
      ["backslash.svg", "a backslash"],
      ["image-set.svg", "image-set("],
      ["animate.svg", "<animate"],
      ["set.svg", "<set"],
    ]) {
      const result = sizeSvg(body(name));
      assert.ok(result instanceof Error, name);
      assert.equal(result.message, `contains ${found}`, name);
    }
  });

  test("local url(#…) references pass the checks", () => {
    assert.ok(Buffer.isBuffer(sizeSvg(body("url-local.svg"))));
  });

  test("a card symbol drawn only in dark colours is a template image; the others keep their colours", async () => {
    const paths = await written({ [WU]: body("dark-only.svg"), [HALF]: body("light-fill.svg") });
    const contents = (stem) => readFileSync(path.join(paths.assetDir, `CardSymbols/${stem}.imageset/Contents.json`), "utf8");
    assert.equal(contents("WU"), imageSetContents("WU", "template"));
    assert.equal(contents("HALF"), imageSetContents("HALF", "original"));
    assert.equal(contents("1000000"), imageSetContents("1000000", "original"));
    assert.deepEqual(checkSymbolImages(paths), []);
  });

  test("a changed body replaces the committed image and its lock entry", async () => {
    const paths = await written();
    const network = fakeNetwork(routes({ [WU]: body("WU-changed.svg") }));
    await writeSymbolImages({ ...paths, fetch: network.fetch, sleep: network.sleep, force: true });
    const sized = readFileSync(path.join(paths.assetDir, "CardSymbols/WU.imageset/WU.svg"), "utf8");
    assert.equal(sized, '<svg width="32" height="32" xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 100"><circle fill="#999" cx="50" cy="50" r="40"/></svg>\n');
    const entry = JSON.parse(readFileSync(paths.lockPath, "utf8")).images.find((image) => image.asset === "CardSymbols/WU");
    assert.equal(entry.source_sha256, sha256(body("WU-changed.svg")));
    assert.equal(entry.sha256, sha256(Buffer.from(sized)));
    assert.deepEqual(checkSymbolImages(paths), []);
  });
});

describe("isSingleDark", () => {
  const svg = (inner) => Buffer.from(`<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 10 10">${inner}</svg>`);

  test("a body whose every fill and stroke is dark", () => {
    assert.equal(isSingleDark(body("dark-only.svg")), true);
    assert.equal(isSingleDark(svg('<path fill="#000"/>')), true);
    assert.equal(isSingleDark(svg("<style>path { fill: #111212 !important }</style><path/>")), true);
  });

  test("a body with a light colour", () => {
    assert.equal(isSingleDark(body("light-fill.svg")), false);
    assert.equal(isSingleDark(body("WU.svg")), false);
    assert.equal(isSingleDark(svg('<path fill="#000" stroke="#fff"/>')), false);
    assert.equal(isSingleDark(svg('<path style="fill:#000;stroke:#CAC5C0"/>')), false);
  });

  test("a body with no colour, only none, or a colour the rule does not read", () => {
    assert.equal(isSingleDark(body("HALF.svg")), false);
    assert.equal(isSingleDark(svg('<path fill="none" stroke="none"/>')), false);
    assert.equal(isSingleDark(svg('<path fill="#000"/><path fill="url(#g)"/>')), false);
    assert.equal(isSingleDark(svg('<path fill="#000"/><path fill="currentColor"/>')), false);
  });

  test("the threshold is a relative luminance of 0.2", () => {
    // #7c7c7c is 0.2016 and #7b7b7b 0.1981.
    assert.equal(isSingleDark(svg('<path fill="#7b7b7b"/>')), true);
    assert.equal(isSingleDark(svg('<path fill="#7c7c7c"/>')), false);
  });
});

describe("checkSymbolImages", () => {
  test("passes on the written fixture", async () => {
    const paths = await written();
    assert.deepEqual(checkSymbolImages(paths), []);
  });

  test("reports a missing image", async () => {
    const paths = await written();
    rmSync(path.join(paths.assetDir, "CardSymbols/HALF.imageset"), { recursive: true });
    const problems = checkSymbolImages(paths);
    assert.equal(problems.length, 1);
    assert.match(problems[0], /CardSymbols\/HALF/);
    assert.match(problems[0], /missing/);
  });

  test("reports an extra image", async () => {
    const paths = await written();
    cpSync(path.join(paths.assetDir, "SetIcons/m10.imageset"), path.join(paths.assetDir, "SetIcons/old.imageset"), { recursive: true });
    const problems = checkSymbolImages(paths);
    assert.equal(problems.length, 1);
    assert.match(problems[0], /SetIcons\/old/);
  });

  // Rewrites one lock entry with `change` applied, keeping the lock in the script's format.
  function editLock(paths, change) {
    const lock = JSON.parse(readFileSync(paths.lockPath, "utf8"));
    change(lock);
    writeFileSync(paths.lockPath, `${JSON.stringify(lock, null, 2)}\n`);
  }
  // Replaces a committed SVG and moves its lock entry's sha256 and bytes to match it.
  function tamper(paths, asset, text) {
    const [namespace, stem] = asset.split("/");
    writeFileSync(path.join(paths.assetDir, `${namespace}/${stem}.imageset/${stem}.svg`), text);
    editLock(paths, (lock) => {
      const entry = lock.images.find((image) => image.asset === asset);
      entry.sha256 = sha256(Buffer.from(text));
      entry.bytes = Buffer.byteLength(text);
    });
  }

  test("reports a changed SVG whose sha256 and bytes in the lock were changed to match", async () => {
    const paths = await written();
    tamper(paths, "CardSymbols/WU", SIZED["CardSymbols/WU"].replace("#ccc", "#ddd"));
    const problems = checkSymbolImages(paths);
    assert.equal(problems.length, 1, problems.join("\n"));
    assert.match(problems[0], /CardSymbols\/WU/);
    assert.match(problems[0], /source_sha256/);
  });

  test("reports a committed SVG that fails the SVG checks, even when both hashes match it", async () => {
    const paths = await written();
    const served = '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 100" onload="void 0"><circle fill="#ccc" cx="50" cy="50" r="50"/></svg>\n';
    const committed = served.replace("<svg", '<svg width="32" height="32"');
    tamper(paths, "CardSymbols/WU", committed);
    editLock(paths, (lock) => {
      lock.images.find((image) => image.asset === "CardSymbols/WU").source_sha256 = sha256(Buffer.from(served));
    });
    const problems = checkSymbolImages(paths);
    assert.equal(problems.length, 1, problems.join("\n"));
    assert.match(problems[0], /CardSymbols\/WU/);
    assert.match(problems[0], /on… event attribute/);
  });

  test("reports a committed SVG without the natural size the script adds", async () => {
    const paths = await written();
    tamper(paths, "CardSymbols/WU", body("WU.svg").toString("utf8"));
    const problems = checkSymbolImages(paths);
    assert.equal(problems.length, 1, problems.join("\n"));
    assert.match(problems[0], /CardSymbols\/WU/);
  });

  test("reports a lock whose images are out of order", async () => {
    const paths = await written();
    editLock(paths, (lock) => lock.images.reverse());
    const problems = checkSymbolImages(paths);
    assert.equal(problems.length, 1, problems.join("\n"));
    assert.match(problems[0], /symbol-images\.lock\.json/);
  });

  test("reports a lock that lists an image twice", async () => {
    const paths = await written();
    editLock(paths, (lock) => lock.images.splice(1, 0, { ...lock.images[0] }));
    const problems = checkSymbolImages(paths);
    assert.ok(problems.some((problem) => /CardSymbols\/1000000 .*more than once/.test(problem)), problems.join("\n"));
  });

  test("reports changed bytes", async () => {
    const paths = await written();
    writeFileSync(path.join(paths.assetDir, "CardSymbols/WU.imageset/WU.svg"), SIZED["CardSymbols/WU"].replace("#ccc", "#ddd"));
    const problems = checkSymbolImages(paths);
    assert.equal(problems.length, 1);
    assert.match(problems[0], /CardSymbols\/WU/);
  });

  test("reports a dark-only card symbol that is not a template image", async () => {
    const paths = await written({ [WU]: body("dark-only.svg") });
    writeFileSync(path.join(paths.assetDir, "CardSymbols/WU.imageset/Contents.json"), imageSetContents("WU", "original"));
    const problems = checkSymbolImages(paths);
    assert.equal(problems.length, 1);
    assert.match(problems[0], /CardSymbols\/WU\.imageset\/Contents\.json/);
  });

  test("reports a changed seed hash", async () => {
    const paths = await written();
    writeFileSync(path.join(paths.seedDir, "sets_seed.json"), `${readFileSync(path.join(paths.seedDir, "sets_seed.json"), "utf8")}\n`);
    const problems = checkSymbolImages(paths);
    assert.equal(problems.length, 1);
    assert.match(problems[0], /sets_seed\.json/);
  });

  test("reports a seed symbol with no committed image", async () => {
    const paths = await written();
    const symbols = readSeed(paths.seedDir, "symbology_seed.json");
    writeSeed(paths.seedDir, "symbology_seed.json", [...symbols, { symbol: "{T}", svg_uri: CARD("T"), english: "tap this permanent" }]);
    const problems = checkSymbolImages(paths);
    assert.ok(problems.some((problem) => /CardSymbols\/T\b/.test(problem)), problems.join("\n"));
  });

  test("reports a missing lock", async () => {
    const paths = await written();
    rmSync(paths.lockPath);
    assert.ok(checkSymbolImages(paths).length > 0);
  });
});

describe("command line", () => {
  test("--check with --force is a usage error", () => {
    const result = spawnSync(process.execPath, [SCRIPT, "--check", "--force"], { encoding: "utf8" });
    assert.equal(result.status, 2);
  });

  test("an unknown argument is a usage error", () => {
    const result = spawnSync(process.execPath, [SCRIPT, "--seed"], { encoding: "utf8" });
    assert.equal(result.status, 2);
  });
});

describe("the repository", () => {
  test("the committed symbol images and lock match the seed bundle", () => {
    const problems = checkSymbolImages({
      seedDir: path.join(REPOSITORY_ROOT, "src/catalog-seed/mtg"),
      assetDir: path.join(REPOSITORY_ROOT, "src/ios/Grimoire/Resources/Symbols.xcassets"),
      lockPath: path.join(REPOSITORY_ROOT, "src/ios/Config/symbol-images.lock.json"),
    });
    assert.deepEqual(problems, [], `${problems.join("\n")}\n${RUN_HINT}`);
  });
});
