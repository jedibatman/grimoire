## Why

In the iPhone app's dark mode, filled buttons draw white text on light gold, at 1.9:1, which is hard to read. The palette has a dark color for text on that gold, `onAccent`, but the system's prominent button does not use it. The build of `add-ios-collection-portability` found this, fixed the buttons it owns, and left the rest "for a later change" (its archived design, Build Record).

Measuring the fix showed a second fault in both appearances: while a filled button is held down, iOS fades its text into the fill. A toolbar's Save drops to 1.2:1 in dark and 1.3:1 in light, whatever color the text has.

**Status: approved. The code is built on `change/readable-ios-filled-buttons/a`; the Repository Owner approved the plan on 12/24/2026, and the merge once the full iPhone suite and `pnpm validate` pass.**

## What Changes

- Every filled button in the iPhone app uses one shared style, `.buttonStyle(.filled)`: `onAccent` text on `accent`.
- While pressed, the fill turns `accentStrong`, as the web's filled button does on hover, and the text keeps its color.
- A disabled filled button has `muted` text on the system's gray fill.
- A script test fails when app source uses one of the system's prominent button styles.
- **Looks a little different.** Save in the two edit sheets is a flat fill rather than tinted glass. Search Cards and Try Again are slightly larger.
- **Unchanged.** Labels, what each button does, the light palette's colors, events, data, and the web app.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `ios-application`: a new requirement, "Readable Filled Buttons On The Phone".

## Impact

- **App:** `Components/FilledButtonStyle.swift` (new), and the eight files with a filled button in `Collection/`, `Search/`, and `Portability/`.
- **Tests:** `GrimoireTests/Components/FilledButtonStyleTests.swift` and `scripts/ios/filled-buttons.test.mjs`, both new.
- **Docs:** `docs/design/design-system.md`, iPhone Mapping, and the list of script tests in `docs/development/ios.md`.
- **Migrations, events, dependencies, web app:** none.
