// `pnpm ios:test`: runs the iPhone app's test plan on an iOS simulator (design,
// Decision 14). It needs macOS with Xcode, always runs build-catalog.mjs first (that
// script alone decides whether the catalog is up to date), picks a simulator, and runs
// `xcodebuild test` with its build products and result bundles under `.tmp/ios/`.
// Exit codes: xcodebuild's code, the catalog build's nonzero code, 1 when either ends
// by a signal, or 2 when it cannot run. Every step goes through an injected runner, so
// the tests run anywhere.
import { spawnSync } from "node:child_process";
import { mkdirSync, realpathSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

export const UNSUPPORTED_PLATFORM = "pnpm ios:test runs only on a Mac with Xcode.";
export const XCODE_MISSING = "Xcode is not installed or not selected; run xcode-select.";
export const SIMULATOR_VARIABLE = "GRIMOIRE_IOS_SIMULATOR";

const MINIMUM_IOS = [27, 0, 0];
const RESULTS_DIRECTORY = ".tmp/ios/results";
const REPOSITORY_ROOT = fileURLToPath(new URL("../..", import.meta.url));

// [major, minor, patch] of an iOS runtime identifier such as
// com.apple.CoreSimulator.SimRuntime.iOS-27-2 or its device-specific form
// com.apple.CoreSimulator.SimRuntime.iOS-27-2-iPhone19-4; null for other platforms.
export function iosRuntimeVersion(runtime) {
  const match = /\.SimRuntime\.iOS-(\d+)-(\d+)(?:-(\d+))?(?:-[A-Za-z].*)?$/.exec(runtime);
  if (!match) return null;
  return [Number(match[1]), Number(match[2]), Number(match[3] ?? 0)];
}

function compareVersions(left, right) {
  for (let index = 0; index < 3; index += 1) {
    if (left[index] !== right[index]) return left[index] - right[index];
  }
  return 0;
}

function compareNames(left, right) {
  if (left.name === right.name) return 0;
  return left.name < right.name ? -1 : 1;
}

// Every available device on an iOS runtime, newest runtime first, then by name.
function iosDevices(simctl) {
  const devices = [];
  for (const [runtime, list] of Object.entries(simctl?.devices ?? {})) {
    const version = iosRuntimeVersion(runtime);
    if (!version || !Array.isArray(list)) continue;
    for (const device of list) {
      if (device?.isAvailable === false || typeof device?.udid !== "string" || typeof device?.name !== "string") continue;
      devices.push({ version, udid: device.udid, name: device.name });
    }
  }
  return devices.sort((left, right) => compareVersions(right.version, left.version) || compareNames(left, right));
}

// Picks the simulator from parsed `xcrun simctl list devices available --json` output.
// `requested` (the variable's value) matches a device's UDID in any case or its exact
// name, on any iOS runtime, preferring the newest. Without it, the choice is the first
// device whose name starts with "iPhone", by name, on the newest iOS runtime at or above
// 27.0 that has one. Answers { udid, name } or { error }.
export function chooseSimulator(simctl, requested = "") {
  const devices = iosDevices(simctl);
  if (requested) {
    const wanted = requested.toLowerCase();
    const found = devices.find((device) => device.udid.toLowerCase() === wanted || device.name === requested);
    if (found) return { udid: found.udid, name: found.name };
    return { error: `${SIMULATOR_VARIABLE} is "${requested}", which names no available iOS simulator.` };
  }
  const found = devices.find(
    (device) => device.name.startsWith("iPhone") && compareVersions(device.version, MINIMUM_IOS) >= 0,
  );
  if (found) return { udid: found.udid, name: found.name };
  return {
    error: `No available iPhone simulator runs iOS 27.0 or later; add one in Xcode, or set ${SIMULATOR_VARIABLE} to a simulator name or UDID.`,
  };
}

// Grimoire-<UTC yyyyMMddTHHmmssZ>.xcresult
export function resultBundleName(date) {
  const stamp = date.toISOString().replace(/\.\d{3}Z$/, "Z").replaceAll("-", "").replaceAll(":", "");
  return `Grimoire-${stamp}.xcresult`;
}

export function xcodebuildArguments(udid, date) {
  return [
    "test",
    "-project", "src/ios/Grimoire.xcodeproj",
    "-scheme", "Grimoire",
    "-testPlan", "Grimoire",
    "-destination", `id=${udid}`,
    "-derivedDataPath", ".tmp/ios/DerivedData",
    "-resultBundlePath", `${RESULTS_DIRECTORY}/${resultBundleName(date)}`,
  ];
}

function notStarted(command, args, result) {
  return `Could not start ${[command, ...args].join(" ")}: ${result.error.message}`;
}

// `run(command, args, { capture })` answers { status, stdout, error }: `error` is set
// when the command could not start, and status is null then or when it ended by a
// signal; with `capture`, stdout is its text. `makeDirectory` makes a folder, with its
// parents, under the repository root.
export function runIosTest({ platform, env, now, run, makeDirectory, report }) {
  if (platform !== "darwin") {
    report(UNSUPPORTED_PLATFORM);
    return 2;
  }
  if (run("xcrun", ["--find", "xcodebuild"], { capture: true }).status !== 0) {
    report(XCODE_MISSING);
    return 2;
  }

  const catalogArgs = ["scripts/ios/build-catalog.mjs"];
  const catalog = run(process.execPath, catalogArgs);
  if (catalog.error) {
    report(notStarted(process.execPath, catalogArgs, catalog));
    return 2;
  }
  if (catalog.status !== 0) return catalog.status ?? 1;

  const listArgs = ["simctl", "list", "devices", "available", "--json"];
  const listing = run("xcrun", listArgs, { capture: true });
  if (listing.error) {
    report(notStarted("xcrun", listArgs, listing));
    return 2;
  }
  let simctl = null;
  if (listing.status === 0) {
    try {
      simctl = JSON.parse(listing.stdout);
    } catch {
      simctl = null;
    }
  }
  const simulator = chooseSimulator(simctl, env[SIMULATOR_VARIABLE] ?? "");
  if (simulator.error) {
    report(simulator.error);
    return 2;
  }

  makeDirectory(RESULTS_DIRECTORY);
  const testArgs = xcodebuildArguments(simulator.udid, now());
  const result = run("xcodebuild", testArgs);
  if (result.error) {
    report(notStarted("xcodebuild", testArgs, result));
    return 2;
  }
  return result.status ?? 1;
}

function runCommand(command, args, { capture = false } = {}) {
  const result = spawnSync(command, args, {
    cwd: REPOSITORY_ROOT,
    encoding: "utf8",
    maxBuffer: 64 * 1024 * 1024,
    stdio: capture ? ["ignore", "pipe", "inherit"] : "inherit",
  });
  return { status: result.error ? null : result.status, stdout: result.stdout ?? "", error: result.error };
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
  process.exitCode = runIosTest({
    platform: process.platform,
    env: process.env,
    now: () => new Date(),
    run: runCommand,
    makeDirectory: (directory) => mkdirSync(path.join(REPOSITORY_ROOT, directory), { recursive: true }),
    report: (line) => console.error(line),
  });
}
