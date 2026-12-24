## Context

The app's filled buttons used SwiftUI's `.borderedProminent` with an `accent` tint. The system picks white for the text, which suits the light palette's brown (6.3:1) and not the dark palette's gold (1.9:1). `add-ios-collection-portability` set the text color on its own buttons.

**Order of work.** The code was drafted and measured before this change was written. The task began as a one-token correction. The first review judged that the shared component, the pressed look, and a rule for every filled button make it nontrivial, so this change was written then. The plan review therefore read the plan beside a draft, and nothing merges before the Repository Owner approves both.

## Goals / Non-Goals

**Goals:** readable text on every filled button, in light and dark, enabled, pressed, and disabled; one style; a check that keeps it so.

**Non-Goals:** the system's bordered and borderless buttons, whose disabled text stays the system's faint gray; new palette values; higher-contrast variants for Increase Contrast, which no token has.

## Decisions

### Decision 1: One style that draws its own fill

`FilledButtonStyle` is a `ButtonStyle` in `src/ios/Grimoire/Components/FilledButtonStyle.swift`, used as `.buttonStyle(.filled)`:

| State | Text | Fill |
| --- | --- | --- |
| Enabled | `onAccent` | `accent` |
| Pressed | `onAccent` | `accentStrong` |
| Disabled | `muted` | the system's secondary fill, the gray of the disabled bordered buttons beside it |

The fill is a capsule at least 44 points tall, with padding that keeps Add as tall as the bordered buttons beside it. The button remains a SwiftUI `Button`, so its role, traits, and disabled state are the system's. `FilledButtonLabel` holds the drawing apart from the style, so a test can draw the pressed state.

In a toolbar, the item sets `.sharedBackgroundVisibility(.hidden)`; otherwise iOS draws its glass around the fill.

Rejected:

- **Keep `.borderedProminent` and set the text color.** This was the first draft. It fixes the enabled text only: held down, Save measured 1.6:1 in dark and 1.3:1 in light, and Edit Group 2.8:1 in light, because iOS fades the text. A disabled Add measured 3.5:1.
- **Repeat the text color on each button.** Nothing would keep the next button right.

### Decision 2: A script test keeps the system's style out

`scripts/ios/filled-buttons.test.mjs` reads every Swift file under `src/ios/Grimoire` and fails on `.borderedProminent`, `.glassProminent`, or their type names, outside comment lines. It runs in `pnpm test:scripts`, so CI, which has no Xcode, runs it too.

`FilledButtonStyleTests` draws the style in a window in both appearances and measures the pixels. A control draws the system's style and expects it to be unreadable in dark, so the measurement is known to see the defect.

## Coordination

- `add-ios-card-scanning` shares `CollectionEmptyState.swift`; its branch edits other lines. Its `Scan/ScanListSheet.swift` and `Scan/ScanTab.swift` use `.borderedProminent` with their own `onAccent`. After it merges `main`, the script test fails until they use `.buttonStyle(.filled)`. That change makes the edit, in files it owns.
- `deck-builder-loop` shares `docs/design/design-system.md`, and `add-ios-card-scanning` shares `docs/development/ios.md`.

## Risks / Trade-offs

- **The app's filled button no longer follows the system's.** A new iOS look for prominent buttons will not reach it. The gain is text that stays readable while pressed.
- **A disabled Add now reads more clearly than the disabled bordered buttons beside it.** Its gray fill still sets it apart from the gold.

## Review Focus

- No filled button is missed, and none loses its action, traits, or disabled state.
- The tests fail on the old code.
- The toolbar's Save looks right in both sheets.

## Owner Approval

The Repository Owner approved the plan on 12/24/2026, and the merge into local `main` once a full `pnpm ios:test` run and `pnpm validate` pass.

## Review Record

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
| Draft code (12/24/2026) | Independent general-purpose subagent | 2, and the verdict that this needs a change: nothing kept a screen from returning to the system's style; the scanning branch still uses it. Minor (4): a literal 12 for `Spacing.md`; the disabled test draws on a plain background; the disabled Add stands out from its neighbors; two identical wrappers | Decision 2's script test added; Coordination names the scanning files; `Spacing.md` used; wrapped text centered. The neighbors are recorded under Risks. The wrappers stay |
| Plan 1 and rereview of the code (12/24/2026) | Same reviewer | Plan, 2: the iOS guide's list of script tests left out the new one; nothing recorded that the tests fail on the old code. Code: none. Minor (4): no look at a wrapped label at the largest text size; two long comment lines; a rounding; task 3.2 left out two checks | All corrected. The reviewer said that with the two plan points fixed this way there is no further material feedback on the plan or the code |

## Build Record

All runs on 12/24/2026, iPhone 18 Pro simulators, iOS 27.2, made for this change. Contrast of the text against the fill, from full-size screenshots of the running app:

| Button | Dark, before | Dark, after | Light, before | Light, after |
| --- | --- | --- | --- | --- |
| Save, Add To Collection sheet | 1.9 | 9.3 | 6.4 | 6.3 |
| Edit Group | 1.9 | 9.3 | 6.3 | 6.3 |
| Add, enabled | 1.9 | 9.3 | 6.3 | 6.3 |
| Add, disabled | 1.7 | 4.9 | 1.6 | 6.2 |
| Save, held down | 1.2 | 11.7 | 1.3 | 8.5 |
| Edit Group, held down | 1.5 | 11.7 | 2.8 | 8.5 |

**On the old code.** `filled-buttons.test.mjs` run over the app sources before this change fails and names nine uses in eight files; over this change it passes. The control in `FilledButtonStyleTests` draws the old style in dark and passes only while its text is under 4.5:1.

**Largest text size.** On the running app in dark, Add To Collection wraps to two centered lines and reads clearly; Search Cards, in light, grows and stays on one line. VoiceOver was not tried.

A disabled Save in a toolbar and the import button, enabled and disabled, were drawn in a test window in both appearances and looked right. The two Try Again buttons use the same style and were not seen on screen, because a UI test cannot make the read fail.

**Acceptance (3.2)**

| Check | Result |
| --- | --- |
| `pnpm ios:test` on the final code (`25aa9e43`), load average about 5 | pass: 1,074 unit and package tests and 49 UI tests |
| `PortabilityUITests`, three times each, before that run | 24 of 24 passed |
| `pnpm validate` on `25aa9e43` | pass |
| `pnpm test:scripts`, `pnpm check:naming`, `pnpm run check:openspec`, `pnpm run check:docs`, strict `openspec validate`, `git diff --check` | pass |

Two earlier full runs failed, neither because of this change:

- **One UI test, on a very busy Mac.** `testABackupOpenedOverAnAlertKeepsTheAlert` stopped with "Timed out while opening the default app for a URL". Repeated under the same load it did so with this change and on the code before it (`575a287e`). On a quiet Mac, with the extra app below removed, it passed in all four runs.
- **Five UI tests, on a quiet Mac.** The comparison build of the older code had no `Local.xcconfig`, so it was installed on the same simulator under the fallback ID `org.example.grimoire`, and iOS opened the test's backup file in that app. With it removed, all five passed four times.

**Before the merge (3.3).** With `main` at `bc2bd16b` merged in (`f96722cb`), on 12/24/2026: `pnpm ios:test` passed (1,074 unit and package tests and 49 UI tests), `pnpm validate` passed in 10m12s (.NET 1,710, 461, and 5,913 passed, none failed, 12 explicit tests not run), and so did `pnpm check:write-set`, `pnpm check:naming`, `pnpm run check:docs`, and `pnpm run check:openspec`.
