// Every filled button in the iPhone app takes the shared style (change
// readable-ios-filled-buttons, Decision 2): the system's prominent styles draw white text,
// which is hard to read on the dark palette's gold.
import assert from "node:assert/strict";
import { readdirSync, readFileSync } from "node:fs";
import { describe, test } from "node:test";

const APP_FOLDER = new URL("../../src/ios/Grimoire/", import.meta.url);
const SYSTEM_STYLE = /\.(?:borderedProminent|glassProminent)\b|\b(?:BorderedProminent|GlassProminent)ButtonStyle\b/;

// The lines of Swift text that use a system prominent style, leaving out comment lines.
function systemStyleLines(text) {
  return text
    .split("\n")
    .flatMap((line, index) => (!line.trim().startsWith("//") && SYSTEM_STYLE.test(line) ? [index + 1] : []));
}

describe("filled buttons", () => {
  test("no app source uses a system prominent style", () => {
    const files = readdirSync(APP_FOLDER, { recursive: true }).filter((name) => name.endsWith(".swift"));
    assert.ok(files.length > 0, "no Swift files found");
    const found = files.flatMap((name) =>
      systemStyleLines(readFileSync(new URL(name, APP_FOLDER), "utf8")).map((line) => `src/ios/Grimoire/${name}:${line}`),
    );
    assert.deepEqual(found, [], "use .buttonStyle(.filled) instead");
  });

  test("each system prominent style is found, and a comment is not", () => {
    assert.deepEqual(systemStyleLines("a\n  .buttonStyle(.borderedProminent)"), [2]);
    assert.deepEqual(systemStyleLines(".buttonStyle(.glassProminent)"), [1]);
    assert.deepEqual(systemStyleLines(".buttonStyle(BorderedProminentButtonStyle())"), [1]);
    assert.deepEqual(systemStyleLines("/// not `.borderedProminent`\n.buttonStyle(.filled)\n.buttonStyle(.bordered)"), []);
  });
});
