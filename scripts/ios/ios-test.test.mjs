import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { describe, test } from "node:test";

import {
  SIMULATOR_VARIABLE,
  UNSUPPORTED_PLATFORM,
  XCODE_MISSING,
  chooseSimulator,
  iosRuntimeVersion,
  resultBundleName,
  runIosTest,
  xcodebuildArguments,
} from "./ios-test.mjs";

// Recorded from `xcrun simctl list devices available --json` on Xcode 27.2, with
// paths, sizes, and timestamps dropped, plus an older iOS runtime and a watchOS one.
const SAMPLE = JSON.parse(readFileSync(new URL("./fixtures/simctl-devices.json", import.meta.url), "utf8"));
const SAMPLE_TEXT = JSON.stringify(SAMPLE);
const CLOCK = new Date(Date.UTC(2026, 11, 14, 9, 5, 7));

const IPHONE_17 = "927E09B7-1B20-4457-9C5A-5FD7B494984D";
const IPHONE_AIR = "4D6F5FA9-128E-4BCB-AA56-FC0A93CEDE10";
const IPHONE_16_ON_26 = "0F3C1A52-6B7E-4D2A-9C11-3E5B7A9D1F20";

// A runner that answers each command from `answers` and records every call.
function stubRunner(answers = {}) {
  const calls = [];
  const run = (command, args, options = {}) => {
    calls.push({ command, args, capture: Boolean(options.capture) });
    const key = command === process.execPath ? "catalog" : `${command} ${args[0]}`;
    const answer = answers[key] ?? { status: 0, stdout: "" };
    return typeof answer === "function" ? answer(args) : answer;
  };
  return { run, calls };
}

function runWith({ platform = "darwin", env = {}, answers = {} } = {}) {
  const messages = [];
  const { run, calls } = stubRunner({
    "xcrun simctl": { status: 0, stdout: SAMPLE_TEXT },
    ...answers,
  });
  const makeDirectory = (directory) => calls.push({ command: "mkdir", args: [directory], capture: false });
  const code = runIosTest({ platform, env, now: () => CLOCK, run, makeDirectory, report: (line) => messages.push(line) });
  return { code, calls, messages, commands: calls.map((call) => [call.command, ...call.args].join(" ")) };
}

const spawnFailure = (code) => ({ status: null, stdout: "", error: Object.assign(new Error(`spawn failed ${code}`), { code }) });

describe("platform and Xcode checks", () => {
  test("a non-macOS platform exits 2 with the message and runs nothing", () => {
    const result = runWith({ platform: "linux" });
    assert.equal(result.code, 2);
    assert.deepEqual(result.messages, [UNSUPPORTED_PLATFORM]);
    assert.equal(UNSUPPORTED_PLATFORM, "pnpm ios:test runs only on a Mac with Xcode.");
    assert.deepEqual(result.calls, []);
  });

  test("a failing xcrun --find xcodebuild exits 2 and runs nothing else", () => {
    const result = runWith({ answers: { "xcrun --find": { status: 1, stdout: "" } } });
    assert.equal(result.code, 2);
    assert.deepEqual(result.messages, [XCODE_MISSING]);
    assert.equal(XCODE_MISSING, "Xcode is not installed or not selected; run xcode-select.");
    assert.deepEqual(result.commands, ["xcrun --find xcodebuild"]);
    assert.equal(result.calls[0].capture, true);
  });

  test("an xcrun that cannot start or ends by a signal counts as missing Xcode", () => {
    for (const answer of [spawnFailure("ENOENT"), { status: null, stdout: "" }]) {
      const result = runWith({ answers: { "xcrun --find": answer } });
      assert.equal(result.code, 2);
      assert.deepEqual(result.messages, [XCODE_MISSING]);
      assert.equal(result.calls.length, 1);
    }
  });
});

describe("command sequence", () => {
  test("every run builds the catalog before xcodebuild, then exits with xcodebuild's code", () => {
    const result = runWith({ answers: { "xcodebuild test": { status: 65, stdout: "" } } });
    assert.equal(result.code, 65);
    assert.deepEqual(result.messages, []);
    assert.deepEqual(result.commands, [
      "xcrun --find xcodebuild",
      `${process.execPath} scripts/ios/build-catalog.mjs`,
      "xcrun simctl list devices available --json",
      "mkdir .tmp/ios/results",
      ["xcodebuild", ...xcodebuildArguments(IPHONE_17, CLOCK)].join(" "),
    ]);
    assert.deepEqual(result.calls.map((call) => call.capture), [true, false, true, false, false]);
  });

  test("the results folder is made only when xcodebuild is about to run", () => {
    const stopped = runWith({ answers: { catalog: { status: 1, stdout: "" } } });
    assert.ok(!stopped.commands.includes("mkdir .tmp/ios/results"));
    const unpicked = runWith({ env: { [SIMULATOR_VARIABLE]: "iPhone 3G" } });
    assert.ok(!unpicked.commands.includes("mkdir .tmp/ios/results"));
  });

  test("a child that cannot start exits 2 and says what failed", () => {
    const cases = [
      ["catalog", `${process.execPath} scripts/ios/build-catalog.mjs`],
      ["xcrun simctl", "xcrun simctl list devices available --json"],
      ["xcodebuild test", "xcodebuild test"],
    ];
    for (const [key, commandLine] of cases) {
      const result = runWith({ answers: { [key]: spawnFailure("EACCES") } });
      assert.equal(result.code, 2, key);
      assert.equal(result.messages.length, 1, key);
      assert.ok(result.messages[0].startsWith(`Could not start ${commandLine}`), result.messages[0]);
      assert.match(result.messages[0], /spawn failed EACCES/);
      assert.equal(result.commands.at(-1).startsWith(commandLine), true, key);
    }
  });

  test("a passing run exits 0", () => {
    assert.equal(runWith().code, 0);
  });

  test("a failed catalog build stops the run with its code before xcodebuild", () => {
    const result = runWith({ answers: { catalog: { status: 1, stdout: "" } } });
    assert.equal(result.code, 1);
    assert.deepEqual(result.commands, ["xcrun --find xcodebuild", `${process.execPath} scripts/ios/build-catalog.mjs`]);
  });

  test("a catalog build usage error keeps its own code", () => {
    assert.equal(runWith({ answers: { catalog: { status: 2, stdout: "" } } }).code, 2);
  });

  test("a catalog build or xcodebuild ended by a signal exits 1", () => {
    assert.equal(runWith({ answers: { catalog: { status: null, stdout: "" } } }).code, 1);
    assert.equal(runWith({ answers: { "xcodebuild test": { status: null, stdout: "" } } }).code, 1);
  });

  test("no simulator found exits 2 naming the variable and never runs xcodebuild", () => {
    const result = runWith({ answers: { "xcrun simctl": { status: 0, stdout: JSON.stringify({ devices: {} }) } } });
    assert.equal(result.code, 2);
    assert.equal(result.messages.length, 1);
    assert.match(result.messages[0], new RegExp(SIMULATOR_VARIABLE));
    assert.ok(!result.commands.some((command) => command.startsWith("xcodebuild")));
  });

  test("a failed or unreadable simulator listing counts as none found", () => {
    for (const answer of [{ status: 1, stdout: "" }, { status: 0, stdout: "not json" }]) {
      const result = runWith({ answers: { "xcrun simctl": answer } });
      assert.equal(result.code, 2);
      assert.match(result.messages[0], new RegExp(SIMULATOR_VARIABLE));
    }
  });

  test("the variable picks the simulator by name and by UDID", () => {
    const byName = runWith({ env: { [SIMULATOR_VARIABLE]: "iPhone Air" } });
    assert.ok(byName.commands.at(-1).includes(`-destination id=${IPHONE_AIR}`));
    const byUdid = runWith({ env: { [SIMULATOR_VARIABLE]: IPHONE_AIR } });
    assert.ok(byUdid.commands.at(-1).includes(`-destination id=${IPHONE_AIR}`));
  });

  test("a variable that names no available simulator exits 2 naming the variable", () => {
    const result = runWith({ env: { [SIMULATOR_VARIABLE]: "iPhone 3G" } });
    assert.equal(result.code, 2);
    assert.match(result.messages[0], new RegExp(`${SIMULATOR_VARIABLE}.*iPhone 3G`));
    assert.ok(!result.commands.some((command) => command.startsWith("xcodebuild")));
  });
});

describe("simulator choice", () => {
  test("the default is the first iPhone by name on the newest iOS runtime at or above 27.0", () => {
    // The sample's first names are an iPad and an iPhone on iOS 26.4; both are skipped.
    assert.deepEqual(chooseSimulator(SAMPLE), { udid: IPHONE_17, name: "iPhone 17" });
  });

  test("an older runtime is skipped even when it is the only one with an iPhone", () => {
    const older = { devices: { "com.apple.CoreSimulator.SimRuntime.iOS-26-4": SAMPLE.devices["com.apple.CoreSimulator.SimRuntime.iOS-26-4"] } };
    assert.match(chooseSimulator(older).error, new RegExp(SIMULATOR_VARIABLE));
  });

  test("an iPad alone is not chosen", () => {
    const ipads = SAMPLE.devices["com.apple.CoreSimulator.SimRuntime.iOS-27-2"].filter((device) => device.name.startsWith("iPad"));
    const result = chooseSimulator({ devices: { "com.apple.CoreSimulator.SimRuntime.iOS-27-2": ipads } });
    assert.match(result.error, new RegExp(SIMULATOR_VARIABLE));
  });

  test("a newer runtime wins over an older one at or above 27.0", () => {
    const newer = { udid: "N", name: "iPhone 20", isAvailable: true };
    const sample = { devices: { ...SAMPLE.devices, "com.apple.CoreSimulator.SimRuntime.iOS-28-0": [newer] } };
    assert.deepEqual(chooseSimulator(sample), { udid: "N", name: "iPhone 20" });
  });

  test("runtimes of one version are pooled and ordered by name", () => {
    const special = { udid: "A", name: "iPhone 10", isAvailable: true };
    const sample = { devices: { ...SAMPLE.devices, "com.apple.CoreSimulator.SimRuntime.iOS-27-2-iPhone19-4": [special] } };
    assert.deepEqual(chooseSimulator(sample), { udid: "A", name: "iPhone 10" });
  });

  test("an unavailable device is skipped", () => {
    const devices = { "com.apple.CoreSimulator.SimRuntime.iOS-27-0": [
      { udid: "X", name: "iPhone 1", isAvailable: false },
      { udid: "Y", name: "iPhone 2", isAvailable: true },
    ] };
    assert.deepEqual(chooseSimulator({ devices }), { udid: "Y", name: "iPhone 2" });
  });

  test("a requested name takes any available device, preferring the newest runtime", () => {
    assert.deepEqual(chooseSimulator(SAMPLE, "iPhone 16"), { udid: IPHONE_16_ON_26, name: "iPhone 16" });
    assert.deepEqual(chooseSimulator(SAMPLE, "iPad Pro 13-inch (M5)").name, "iPad Pro 13-inch (M5)");
    const twice = { devices: {
      "com.apple.CoreSimulator.SimRuntime.iOS-27-0": [{ udid: "OLD", name: "iPhone 17", isAvailable: true }],
      "com.apple.CoreSimulator.SimRuntime.iOS-28-0": [{ udid: "NEW", name: "iPhone 17", isAvailable: true }],
    } };
    assert.equal(chooseSimulator(twice, "iPhone 17").udid, "NEW");
  });

  test("a requested name matches case-sensitively", () => {
    assert.match(chooseSimulator(SAMPLE, "iphone air").error, new RegExp(`${SIMULATOR_VARIABLE}.*iphone air`));
  });

  test("a requested UDID matches in any case", () => {
    assert.equal(chooseSimulator(SAMPLE, IPHONE_AIR.toLowerCase()).udid, IPHONE_AIR);
  });

  test("an empty variable means unset", () => {
    assert.equal(chooseSimulator(SAMPLE, "").udid, IPHONE_17);
  });

  test("iOS runtime versions are read from runtime identifiers", () => {
    assert.deepEqual(iosRuntimeVersion("com.apple.CoreSimulator.SimRuntime.iOS-27-2"), [27, 2, 0]);
    assert.deepEqual(iosRuntimeVersion("com.apple.CoreSimulator.SimRuntime.iOS-27-2-iPhone19-4"), [27, 2, 0]);
    assert.deepEqual(iosRuntimeVersion("com.apple.CoreSimulator.SimRuntime.iOS-27-0-1"), [27, 0, 1]);
    assert.equal(iosRuntimeVersion("com.apple.CoreSimulator.SimRuntime.watchOS-27-0"), null);
    assert.equal(iosRuntimeVersion("com.apple.CoreSimulator.SimRuntime.xrOS-27-0"), null);
  });
});

describe("xcodebuild arguments", () => {
  test("the result bundle is named from the UTC clock", () => {
    assert.equal(resultBundleName(CLOCK), "Grimoire-20261214T090507Z.xcresult");
  });

  test("the arguments name the project, scheme, plan, destination, and .tmp/ios paths", () => {
    assert.deepEqual(xcodebuildArguments("UDID-1", CLOCK), [
      "test",
      "-project", "src/ios/Grimoire.xcodeproj",
      "-scheme", "Grimoire",
      "-testPlan", "Grimoire",
      "-destination", "id=UDID-1",
      "-derivedDataPath", ".tmp/ios/DerivedData",
      "-resultBundlePath", ".tmp/ios/results/Grimoire-20261214T090507Z.xcresult",
    ]);
  });
});
