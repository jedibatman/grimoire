## ADDED Requirements

### Requirement: Readable Filled Buttons On The Phone
Every filled button in the app SHALL use one shared button style. In light and dark, an enabled filled button SHALL show its text in the palette's `onAccent` colour on its `accent` colour, and a pressed one SHALL keep that text colour and change its fill. The text of an enabled, pressed, or disabled filled button SHALL have a contrast of at least 4.5:1 against its fill. A script test run by `pnpm test:scripts` SHALL fail when the app's source uses a system prominent button style.

#### Scenario: A filled button in dark
- **WHEN** the phone is in dark appearance and the reader opens a card's Add To Collection sheet
- **THEN** Save shows dark text on the light gold fill

#### Scenario: A filled button is held down
- **WHEN** the reader holds down Edit Group on a group's detail, in light or dark
- **THEN** the button's fill changes and its text stays readable at 4.5:1 or more

#### Scenario: A filled button is disabled
- **WHEN** Add Cards opens with an empty Card Name
- **THEN** its Add button is gray, and its text is readable at 4.5:1 or more

#### Scenario: A screen uses the system's style
- **WHEN** a Swift file of the app sets `.buttonStyle(.borderedProminent)`
- **THEN** `pnpm test:scripts` fails and names the file and line
