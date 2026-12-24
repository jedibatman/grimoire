## ADDED Requirements

### Requirement: iPhone Tests Pass On A Busy Simulator And A Small Phone
The shared wait of the app's unit tests SHALL limit how often it looks at its condition, not how many seconds pass. A wait whose condition never holds SHALL still end and fail its test. A UI test that needs several rows on screen together, where one scroll can move further than they have room to, SHALL steer by where the rows are once they are built. A UI test that scrolls a list while a keyboard shows SHALL start its drag on the list, above the keyboard. A unit test that measures how a list moves SHALL keep the on-screen keyboard down.

#### Scenario: A full run crowds the main actor
- **WHEN** the whole unit test target runs at once and each look at a condition waits for other tests' work
- **THEN** a wait whose condition comes true within its looks passes, however many seconds they took

#### Scenario: The awaited change never comes
- **WHEN** the app no longer makes the change a test waits for
- **THEN** the wait ends after its last look and the test fails

#### Scenario: Two rows that nearly fill the screen
- **WHEN** a card detail test needs the shown print's row and the one below it on screen together, and a scroll leaves one of them out
- **THEN** the next scroll moves toward the place where both show, up or down

#### Scenario: A list measured beside other tests
- **WHEN** a unit test focuses a field in a hosted list and measures how far the list moves
- **THEN** no on-screen keyboard comes up, and only what the test does moves the list

#### Scenario: Add Cards on a small phone
- **WHEN** the Add Cards UI tests run on an iPhone 17e with the on-screen keyboard up
- **THEN** each drag moves the list, and the tests reach the rows below the options
