# 0008. Interface Copy Conventions

- Status: Accepted
- Current state: Not current
- Date: 2026-12-05
- Related: [decision record 0007](0007-frontend-design-system.md)

## Context

A review of the interface on 2026-12-05 found that its copy followed no written rule:

- Most headings, buttons, and navigation links were in Title Case with every word capitalised, while stat labels, some buttons, and some field labels were in sentence case.
- Problem messages spoke to the person running the server. They named commands, database states, and trace identifiers in the main message, although any signed-in user can meet them.
- Several views offered more than one filled button, so no action stood out as the main one.
- The same action went by different labels from view to view.

[Decision record 0007](0007-frontend-design-system.md) settles how the interface is styled. This record settles how it reads.

## Decision

The Repository Owner chose three conventions on 2026-12-05.

- **Title Case for every label.** Headings, buttons, links, navigation, field labels, table headers, and stat labels are in Title Case, with every word capitalised. Sentences, hints, and messages stay in sentence case.
- **Copy for any signed-in user.** Copy says what happened and what the reader can do. Operator detail (commands, trace identifiers, internal names) sits behind a Details disclosure.
- **One filled action per view.** A view, panel, or dialog has at most one filled button, for the action the reader most likely wants. Other actions are secondary buttons or links.

**Alternatives considered.**
- *Sentence case for labels.* It reads more quietly, but most labels were already in Title Case, so it would have changed more strings and more of the app's look.
- *Title Case with small words in lower case.* It needs a word list and a judgement per label. Capitalising every word needs neither and matches the labels already written.
- *Keep operator wording in the main message.* It suits a one-person install, but a signed-in user who is not the operator cannot run a command, and the wording hides what that reader can do.
- *Leave the number of filled actions to each view.* That is how the views drifted apart.

## Consequences

- `docs/design/design-system.md` states the three conventions under its voice and copy rules, with the smaller rules that follow from them (one verb per action, no ellipses on buttons), and lists where the app does not follow them yet.
- New and changed copy follows the conventions from the date of this record.
- Bringing existing copy into line changes strings that main specs and browser tests quote, so it is a change with spec deltas, not a mechanical edit.
- Moving operator detail behind a disclosure needs a place to put it in every problem panel, which is simpler once the panels share one component.
- One filled action per view needs a second button style for destructive actions, so a confirmation is not forced to choose between the filled accent and an outline.

## Becomes Current When

The application follows all three conventions. Two pieces of work bring that about; neither is proposed yet, and each needs its own approved OpenSpec change, archived with its main-spec sync.

- **The Copy Sweep change** puts every label in Title Case, gives each action one verb, removes ellipses from buttons, and moves operator detail behind a disclosure. It updates the strings the main specs and browser tests quote.
- **The shared-components work** gives buttons their variants, including one for destructive actions, and gives problem panels and dialogs one shell each. One filled action per view becomes current with it.

When both have landed, this record's current state changes in place with a dated line. If either is renamed or split, this section is corrected in place the same way.
