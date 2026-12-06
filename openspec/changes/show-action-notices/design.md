## Context

See `proposal.md` for the motivation. The facts that shape the approach, read at `main` commit `dfc76114`:

- `src/frontend/src/shared/announcer.ts` is 17 lines: a `message` ref, a read-only `announcement`, and `announce(text)`, which clears the ref, waits a tick, and sets the text so a repeated message is spoken again.
- `src/frontend/src/app/AppShell.vue` renders `announcement` in a `div` with `class="visually-hidden"`, `aria-live="polite"`, `aria-atomic="true"`, and `data-testid="app-announcer"`. The element is the last child of `main`, outside `RouterView`, so it outlives every routed view. That is why a message set just before a redirect is still spoken after it.
- `grep -rn "announce(" src/frontend/src | grep -v "\.test\."` returns 78 lines: the definition, two test-harness resets (`features/decks/testing/harness.ts`, `features/playtest/testing/harness.ts`), and 75 call sites. Call Site Classification below lists all 75.
- Many views already show their own visible message and call `announce()` beside it: the import views set a focused `.notice`, the playtest view sets `setupNotice` and `tableNotice`, the confirm dialogs show `message`, and settings shows a `role="status"` notice per section. Those messages need no second visible copy.
- The deck workspace is where the silence is widest. `settle()` in `src/frontend/src/features/decks/queries.ts` is one function behind six call sites (add a card, set a commander from search or from the canvas, change copies, remove a card, remove a commander), and its success, conflict, card-gone, and failure branches only call `announce()`.
- Every dialog is a native `dialog` opened with `showModal()`. A modal dialog sits in the browser's top layer and makes the rest of the page inert, so nothing outside it can be clicked or focused while it is open. The three confirm dialogs close before their outcome is raised (`DeckCanvas.vue`, `DeckListView.vue`, `CollectionListView.vue`). The add-print dialog does not: `CatalogPrintAction.vue` announces at line 206 and then calls `requestClose()` at line 210, which closes the dialog through an asynchronous `router.replace`, so its outcome is raised while the dialog is still open for a moment.
- The frontend boundary rules (`src/frontend/eslint.config.js`) let any layer import `src/shared`, and keep one feature from importing another. Shell components live in `src/app` (`ThemeControl.vue`, `SessionUnavailable.vue`).
- The initial JavaScript budget is 256,000 gzip bytes (`src/frontend/scripts/check-bundle-budgets.mjs`). Anything the shell imports counts against it.
- `foundations.test.ts` rejects a literal in a governed property and a `z-index` that is not a token. The highest layer below the skip link is `--layer-popover` (`20`).
- `followNext()` in `shared/returnNavigation.ts` uses `router.replace` for an in-app return path and a full-page `window.location.assign` for the authorization resume path. Module state does not survive a full-page load.
- The frontend tests have no shared setup file: `vite.config.ts` sets no `test.setupFiles`, and only the decks and playtest harnesses reset the announcer.
- Operator wording is already visible outside the live region: `features/collection/AnalyticsPanel.vue` shows "Ask an operator to grant access" and `features/accounts/externalOutcome.ts` shows "The external identity was linked to your account." The analytics denial text is quoted by the main spec and by `docs/architecture.md`.
- The main specs say outcomes "MUST be announced" in several requirements of `vue-frontend-application`, and quote three messages word for word: the administrator denial, the analytics denial, and the analytics load failure. No requirement names the hidden live region or says a message must be hidden.

## Owner Decisions (2026-12-05)

The owner approved six product changes on 2026-12-05 after a product review, this one first, and made three decisions for it. They are recorded as given:

1. Visible notices are for OUTCOMES AND FAILURES only: saved, deleted, imported, added to deck, access redirects, and errors with no on-page home. PROGRESS messages ("Signing in…", "Checking your session…", "Unlinking…", busy messages) stay screen-reader only, because the busy control already shows them.
2. Undo scope: notices now, plus Undo ONLY where the app can already reverse the action with existing API calls (candidates: removing a card from a deck, changing a deck card quantity). Undo for deleting a collection entry or a whole deck needs backend work and is OUT of scope (belongs to the later Collection and Deck changes). If a candidate turns out not to be cleanly reversible, say so and exclude it with the reason.
3. Defaults the owner accepted: notices appear bottom-right on desktop and bottom-centre on a phone; success notices dismiss after about five seconds and pause on hover or focus; failures stay until dismissed; a success may carry one link action such as "View In Collection".

Standing decisions from 2026-12-05 that apply here (decision record `docs/decisions/0008-interface-copy-conventions.md` and the design system guide): Title Case on labels and buttons; copy written for any signed-in user; one filled action per view; no ellipses on buttons; hand-written CSS with foundation tokens only; no new dependencies.

Five questions the decisions did not settle are under Open Questions For The Owner. On 2026-12-05 the owner chose option (a) for all five and approved the plan: a notice with Undo is not timed; two tones with a stays property; the three operator-worded notices keep their text in this change; adding a card gets no Undo here; every copies change shows a notice with Undo.

## Goals / Non-Goals

**Goals:**

- A sighted reader sees every outcome and every failure that has no other visible home, including after a redirect.
- A screen reader hears each message exactly once, as it does today.
- One mechanism, used the same way by every feature, with its behaviour written in the spec and the guide.
- Undo where it is exact and costs no backend work.

**Non-Goals:**

- A second visible copy of a message the page already shows. A view that sets its own notice, field error, or panel keeps `announce()`.
- Visible progress. Busy controls and status lines already show it.
- Rewording existing messages. The text of each message is kept, apart from the two full stops under Message Text. Operator wording inside existing messages ("Ask an operator…", "external identity") is a copy gap the guide already lists.
- Merging the inline `.notice`, `.notice-error`, and `.warning` patterns, or the three confirm dialogs. This change adds one component and touches none of those.
- Undo beyond the two deck actions (Undo, Excluded).
- A leave-page guard or a confirmation before leaving a live playtest. The guide keeps both as Known Gaps.
- A notice history, a notice centre, or notices that survive a reload.

## Global Constraints

Every value here is exact. Paths are under `src/frontend/src/` unless they start with `docs/` or `src/`.

### Tones And Lifetime

| Tone | Used For | Stripe | Leaves |
| --- | --- | --- | --- |
| `success` | An action worked, or the page changed for a reason that is not a failure | `--success` | By itself after 5,000 ms, or 10,000 ms when it carries a link; only when dismissed when it carries Undo or is raised with `stays: true` |
| `failure` | Something failed, was refused, was not applied, or was not saved | `--danger` | Only when dismissed |

- There are two tones. Whether a notice stays is a property, not a tone: a failure always stays, a notice with Undo always stays, and `stays: true` keeps a success that explains why the page changed without the reader asking (an account switch in another tab, and the console closing after self-demotion). Open Question 2 covers the choice of two tones.
- Tone is never carried by colour alone: every message says in words what happened, and the stripe repeats it.
- The lifetimes are the exported constants `noticeLifetimeMs` (`5000`) and `linkNoticeLifetimeMs` (`10000`).

### Timers

- A timed notice's timer starts when the notice is shown.
- All timers stop while any of these holds: the pointer is over the stack; keyboard focus is inside the stack; the document is hidden (`document.visibilityState === 'hidden'`); a `dialog` element is open (`document.querySelector('dialog[open]')`).
- When none holds any more, every timed notice starts its full lifetime again. Timers restart; they do not resume a remainder.
- An open dialog is a pause condition like the other three, because the stack is inert and dimmed under the dialog and the reader cannot have read it. The stack watches for it with one `MutationObserver` on `document.body` (the `open` attribute, and removed nodes, in the subtree), connected only while a timed notice shows. A notice raised while a dialog is open starts no timer until the dialog closes.

### Stack Rules

- At most three timed notices show (`maxTimedNotices`). A fourth timed notice removes the oldest timed one.
- A notice that stays is never removed by the cap. It leaves only when dismissed, when a notice with its key replaces it, when its owner withdraws it, or when the user changes. Notices that stay simply stack; the stack is no taller than the viewport and scrolls inside itself when it would be.
- Notices are listed oldest first in the document. The stack grows upward from the bottom edge, so the newest is nearest the edge. When the stack scrolls inside itself, a notice that arrives scrolls it to its end, so the newest shows.
- A notice raised with a `key` replaces a showing notice that has the same key: the old one leaves, the new one is added as the newest, and its timer starts fresh.
- A notice raised without a key, with the same tone and text as a showing notice, is treated the same way, whether or not the showing notice has a key, so a repeated message never shows twice. It is still spoken again.
- Notices are cleared when the signed-in user changes, signs in, or signs out (`shared/session.ts` calls `clearNotices()` from `dropUserMemory()`), so no notice or Undo outlives the user it was for. The message about the change itself is raised after the clear.
- Notices are held in memory only. A reload, or any full-page navigation, clears them.

### Placement And Look

- The stack is `position: fixed` with `z-index: var(--layer-notice)`. From 48rem (`--breakpoint-medium`) it sits at the bottom-right, `var(--space-lg)` from both edges, 24rem wide at most. Below 48rem it sits at the bottom-centre, `var(--space-lg)` from the left and right edges. The bottom offset adds `env(safe-area-inset-bottom)`.
- The stack's container takes no pointer events; each notice does.
- A notice is a card: `--surface` background, a one-pixel `--border` border, a `--stripe-width` stripe on its leading edge in the tone's colour, `--radius-sm` corners, `--elevation-popover` shadow, `--space-md` block and `--space-lg` inline padding, and `--text-strong` text at `--leading-body`.
- Its controls sit after the text: the action (when there is one), then Dismiss. Undo and Dismiss are `.button.button-secondary`; a link action is a `RouterLink` with `.text-link`. No control in a notice is a filled button, so a notice never adds a filled action to a view.
- Every colour pair is already in `palette.test.ts`: `text-strong` and `link` on `surface` at 4.5:1, and `accent`, `success`, and `danger` on `surface` at 3:1. No contrast pair is added. A build that picks another surface adds its pairs to that test.
- Motion: a notice fades in and out over `--duration-fast` with `--ease-standard`, the first one included, written inside `@media (prefers-reduced-motion: no-preference)`. For a reader who asks for reduced motion it appears and leaves at once.
- While notices show, the shell sets the page's bottom scroll padding to the stack's measured height from script, the way it sets `--header-block-size` for the header, so a control focused by keyboard scrolls clear of the stack (WCAG 2.4.11). It removes the padding when the stack is empty.

### New Token

| Token | Value | Role |
| --- | --- | --- |
| `--layer-notice` | `50` | Action notices |

It sits between `--layer-popover` (`20`) and `--layer-skip` (`100`): notices cover the header and menus, and the skip link covers notices. A modal dialog is in the top layer and covers everything.

### Assistive Technology

- `notify()` speaks through `announce()`: the text goes to the existing polite live region, once. The stack has no `role="status"`, no `role="alert"`, and no `aria-live`, on itself or any descendant, so adding a notice to the page speaks nothing.
- For a notice with an action, the spoken text is the message followed by one sentence naming the action: "Removed Sol Ring from the deck. Undo is available in Notices." The visible text is the message alone.
- The stack is a `section` with `aria-label="Notices"`, so it is a named region a screen reader can jump to. It is rendered only while a notice shows; an empty landmark is noise.
- Dismiss and Undo each carry `aria-describedby` pointing at their notice's text, so "Dismiss" is read with what it dismisses.
- The stack follows `main` and precedes the footer in the document. A keyboard reader reaches it by Tab after the page content; a screen reader reaches it as the Notices region from its landmark list, and the spoken text names that region. Because neither route is fast, a notice with Undo is never timed (Open Question 1).
- Escape, pressed with focus inside the stack, dismisses the notice that holds focus.

### Focus

- A notice never takes focus when it appears.
- When focus enters the stack from outside, the stack remembers the element focus left.
- When the notice holding focus leaves (Dismiss, Escape, or an Undo that finished and was replaced by its result) and its focused control showed the keyboard focus ring (`:focus-visible`), focus moves to the first control of the next notice, else the previous one; when no notice is left, to the remembered element if it is still in the document; else to the view's heading (`h1[tabindex="-1"]` in `main`), else `main`.
- When the focused control did not show the ring (a press with a pointer), focus skips the neighbouring notices and goes to the remembered element, else the heading, else `main`, so a pointer dismissal never leaves focus inside the stack holding every timer.
- Following a link action dismisses its notice; the path change then moves focus to the new view's heading as every navigation does.
- Timers stop while focus is inside the stack, so a timed notice never leaves from under the reader's focus.

### Message Text

Existing messages keep their text (Open Question 3 covers the operator wording in three of them), with two exceptions that add a full stop so the visible sentences match: "Card created successfully" becomes "Card created successfully." and "Card updated successfully" becomes "Card updated successfully.". New text in this change:

| Where | Text |
| --- | --- |
| Region label | Notices |
| Dismiss button | Dismiss |
| Undo button | Undo |
| Link after adding a print from the catalog | View In Collection |
| Link after creating a card by hand | View Card |
| Spoken suffix for an action | "{Label} is available in Notices." |
| After a sign-in from an emailed link | "You are signed in." |
| Undo of a removal worked | "Restored {name} to the deck." |
| Undo of a removal failed | "{name} could not be restored. Add it again from Add Cards." |
| Undo of a removal met a conflict | "The deck changed, so {name} was not restored. Add it again from Add Cards." |
| Undo of a copies change worked | "{name}: back to {n} copies." (singular "1 copy") |
| Undo of a copies change failed | "{name} could not be changed back. Set its copies from the card's menu." |
| Undo of a copies change met a conflict | "The deck changed, so {name} was not changed back. Set its copies from the card's menu." |

Buttons keep their label while they work; none shows an ellipsis.

## Call Site Classification

Every `announce(` call outside tests at `main` commit `dfc76114`, by file. Class is Outcome (an action finished), Failure (it did not), Progress (it is running), or Other (a state the page reached). Becomes is `notify` with a tone, or Stays (keeps `announce()`, no notice) with the reason. Line numbers are those of that commit.

### Shell And Session

| # | File And Line | Message | Class | Becomes |
| --- | --- | --- | --- | --- |
| 1 | `app/AppShell.vue:185` | Checking your session… | Progress | Stays |
| 2 | `app/AppShell.vue:189` | Still unable to confirm your session. Try again in a moment. | Failure | Stays: the inline session notice with Check Again is on screen. Nothing visible changes on a failed recheck; the guide lists it as a gap |
| 3 | `app/SessionUnavailable.vue:29` | Checking your session… | Progress | Stays |
| 4 | `app/SessionUnavailable.vue:35` | Still unavailable. Try again in a moment. | Failure | Stays: the unavailable panel is on screen. Nothing visible changes on a failed retry; the guide lists it as a gap |
| 5 | `shared/session.ts:206` | You do not have access to that page. (guard redirect to `/`) | Failure | `notify`, `failure` |
| 6 | `shared/session.ts:222` | The same, after a `403` | Failure | `notify`, `failure` |
| 7 | `shared/session.ts:243` | Premium analytics are not enabled for your account yet. Ask an operator to grant analytics access. (guard redirect to `/cards`) | Failure | `notify`, `failure` |
| 8 | `shared/session.ts:259` | The same, after a `403` | Failure | `notify`, `failure` |
| 9 | `shared/session.ts:279` | You are signed in. (a link opened in another tab) | Outcome | `notify`, `success` |
| 10 | `shared/session.ts:293` | `changeMessage(…)`, five texts | Outcome | `notify`: `failure` for the two "so nothing was saved" texts; `success` for "You are signed in. This page now shows your account."; `success` with `stays` for the other two |
| 11 | `shared/session.ts:306` | Grimoire could not confirm your session. This page is unchanged; check again to retry. | Failure | Stays: the inline session notice appears with it |
| 12 | `shared/session.ts:456` | Grimoire could not confirm your session, so nothing was saved. Check again to retry. | Failure | `notify`, `failure`: the inline notice does not say that nothing was saved |
| 13 | `shared/session.ts:462` | Your account changed in another tab, so nothing was saved. Check the page and try again. | Failure | `notify`, `failure` |
| 14 | `shared/session.ts:522` | Signing out… | Progress | Stays |
| 15 | `shared/session.ts:526` | Sign-out did not complete. Try again. | Failure | `notify`, `failure` |
| 16 | `shared/session.ts:530` | You are signed out. | Outcome | `notify`, `success` |

### Accounts, Admin, And Analytics

| # | File And Line | Message | Class | Becomes |
| --- | --- | --- | --- | --- |
| 17 | `features/accounts/ExternalApprovalConfirmView.vue:124` | Checking this link… | Progress | Stays |
| 18 | `features/accounts/ExternalApprovalConfirmView.vue:142` | Approving… | Progress | Stays |
| 19 | `features/accounts/ExternalApprovalConfirmView.vue:151` | The external identity was linked and you are now signed in. | Outcome | `notify`, `success` |
| 20 | `features/accounts/MagicLinkConfirmView.vue:65` | Signing in… | Progress | Stays |
| 21 | `features/accounts/SettingsView.vue:103` | Loading your settings… | Progress | Stays |
| 22 | `features/accounts/SettingsView.vue:261` | The busy message of each settings form | Progress | Stays |
| 23 | `features/accounts/SettingsView.vue:384` | Unlinking {provider}… | Progress | Stays |
| 24 | `features/accounts/SettingsView.vue:438` | Opening {provider}… | Progress | Stays |
| 25 | `features/accounts/LogInView.vue:135` | Opening {provider}… | Progress | Stays |
| 26 | `features/accounts/LogInView.vue:186` | Sending your sign-in link… | Progress | Stays |
| 27 | `features/accounts/EmailChangeConfirmView.vue:84` | Confirming your email change… | Progress | Stays |
| 28 | `features/admin/AdminProductAccessSection.vue:138` | Updated product access for {email}. Your admin access was removed, so the admin console is closing. | Outcome | `notify`, `success` with `stays` |
| 29 | `features/analytics/AnalyticsDashboardView.vue:63` | Premium analytics could not be loaded right now. Please try again from your collection page. | Failure | `notify`, `failure` |

Settings outcomes (email, password, unlink) already show in the section's own `role="status"` notice and never call `announce()`, so they are not in the table and gain no notice.

### Collection

| # | File And Line | Message | Class | Becomes |
| --- | --- | --- | --- | --- |
| 30 | `features/collection/CollectionFormView.vue:139` | Select the matching print before editing that MTG entry. | Other | Stays: the re-identification banner on the catalog list says it |
| 31 | `features/collection/CollectionFormView.vue:239` | Card updated successfully / Card created successfully | Outcome | `notify`, `success`; a create carries View Card |
| 32 | `features/collection/CollectionImportView.vue:121` | The file was not imported. Nothing has been saved. | Failure | Stays: the result panel takes focus |
| 33 | `features/collection/CollectionImportView.vue:123` | Preview ready: {n} copies to add. Nothing has been saved. | Other | Stays: the preview takes focus |
| 34 | `features/collection/CollectionImportView.vue:125` | The import needs attention. Nothing has been saved. | Other | Stays: the preview takes focus |
| 35 | `features/collection/CollectionImportView.vue:171` | The file error | Failure | Stays: the field error is on screen |
| 36 | `features/collection/CollectionImportView.vue:189` | Imported {n} copies into {m} groups. (redirect to `/cards`) | Outcome | `notify`, `success` |
| 37 | `features/collection/CollectionImportView.vue:199` | The stale-preview message | Failure | Stays: the import notice takes focus |
| 38 | `features/collection/CollectionImportView.vue:214` | The conflict or could-not-save message | Failure | Stays: the import notice is on screen |
| 39 | `features/collection/CollectionImportView.vue:221` | Preview discarded. Nothing was saved. | Other | Stays: the preview leaves and focus returns to the file control |
| 40 | `features/collection/CollectionImportView.vue:231` | Showing rows {a} to {b} of {c}. | Other | Stays: the rows caption shows it |
| 41 | `features/collection/CatalogPrintAction.vue:206` | Card created successfully | Outcome | `notify`, `success`, with View In Collection |
| 42 | `features/collection/CollectionListView.vue:136` | Deleted {n} copies of {name}. / {name} was already deleted. | Outcome | `notify`, `success` |

### Decks

| # | File And Line | Message | Class | Becomes |
| --- | --- | --- | --- | --- |
| 43 | `features/decks/queries.ts:107` | The success text of each `settle()` caller | Outcome | `notify`, `success`; the removal and copies call sites add Undo |
| 44 | `features/decks/queries.ts:114` | The deck changed while saving. Try again. | Failure | `notify`, `failure` |
| 45 | `features/decks/queries.ts:118` | That card is no longer in the deck. The deck was refreshed. | Other | `notify`, `failure` |
| 46 | `features/decks/queries.ts:128` | The caller's failure text | Failure | `notify`, `failure` |
| 47 | `features/decks/DeckCanvas.vue:95` | A copies change the server refused | Failure | `notify`, `failure` |
| 48 | `features/decks/DeckCanvas.vue:110` | A commander the server refused | Failure | `notify`, `failure` |
| 49 | `features/decks/DeckCanvas.vue:121` | Another change is still saving. Try again in a moment. | Other | `notify`, `failure` |
| 50 | `features/decks/DeckCanvas.vue:171` | A removal that failed after the dialog was closed | Failure | `notify`, `failure` |
| 51 | `features/decks/DeckCommanderSlot.vue:36` | Another change is still saving. Try again in a moment. | Other | `notify`, `failure` |
| 52 | `features/decks/DeckCommanderSlot.vue:75` | A commander removal that failed after the dialog was closed | Failure | `notify`, `failure` |
| 53 | `features/decks/DeckListView.vue:53` | Another change is still saving. Try again in a moment. | Other | `notify`, `failure` |
| 54 | `features/decks/DeckListView.vue:84` | {name} was deleted. / {name} was already deleted. | Outcome | `notify`, `success` |
| 55 | `features/decks/DeckListView.vue:97` | A deck delete that failed after the dialog was closed | Failure | `notify`, `failure` |
| 56 | `features/decks/DeckFormView.vue:176` | Deck updated. / Deck created. (redirect to the deck) | Outcome | `notify`, `success` |
| 57 | `features/decks/DeckFormView.vue:191` | The deck was not created. The deck list needs attention. | Failure | Stays: the preview takes focus |
| 58 | `features/decks/DeckImportPanel.vue:57` | The mode-changed message | Other | Stays: the panel notice shows it |
| 59 | `features/decks/DeckImportPanel.vue:126` | The preview or save failure | Failure | Stays: the panel notice shows it |
| 60 | `features/decks/DeckImportPanel.vue:163` | The mode-changed message | Other | Stays: the panel notice shows it |
| 61 | `features/decks/DeckImportPanel.vue:168` | The list-changed message | Other | `notify`, `failure`: nothing on the page says the preview was dropped |
| 62 | `features/decks/DeckImportPanel.vue:177` | Preview ready… / The import needs attention… | Other | Stays: the preview takes focus |
| 63 | `features/decks/DeckImportPanel.vue:214` | Import saved: {summary}. | Outcome | Stays: the panel notice takes focus |
| 64 | `features/decks/DeckImportPanel.vue:227` | The stale-preview message | Failure | Stays: the panel notice takes focus |
| 65 | `features/decks/DeckImportPanel.vue:234` | The list-changed message | Other | `notify`, `failure` |
| 66 | `features/decks/DeckImportPanel.vue:238` | The import needs attention. Nothing has been saved. | Other | Stays: the preview takes focus |
| 67 | `features/decks/DeckImportPanel.vue:251` | Preview discarded. Nothing was saved. | Other | Stays: the preview leaves and focus returns to the input |

A failure the confirm dialog shows while it is open (`removeMessage`, `deleteMessage`) never calls `announce()` and gains no notice; rows 50, 52, and 55 are the same failure after the reader closed the dialog.

### Playtest

| # | File And Line | Message | Class | Becomes |
| --- | --- | --- | --- | --- |
| 68 | `features/playtest/PlaytestActions.vue:165` | A choice error ("Choose exactly 2 cards.") | Failure | Stays: the error shows beside the action |
| 69 | `features/playtest/PlaytestSetup.vue:106` | The readiness verdict | Other | Stays: the readiness panel shows it |
| 70 | `features/playtest/PlaytestView.vue:357` | This playtest has ended. Check readiness and start again. | Outcome | Stays: the setup notice shows it |
| 71 | `features/playtest/PlaytestView.vue:401` | Playtest started. You are seat p1. | Outcome | Stays: the table replaces setup and takes focus |
| 72 | `features/playtest/PlaytestView.vue:414` | The not-ready message | Failure | Stays: the setup notice shows it |
| 73 | `features/playtest/PlaytestView.vue:449` | A setup error | Failure | Stays: the setup notice shows it |
| 74 | `features/playtest/PlaytestView.vue:459` | The AI stop reason | Other | Stays: the table notice shows it |
| 75 | `features/playtest/PlaytestView.vue:536` | A table message | Failure | Stays: the table notice shows it |

### Totals

| Becomes | Call Sites |
| --- | --- |
| A visible notice (`notify`) | 33 |
| Stays spoken only: progress | 13 |
| Stays spoken only: the page already shows it | 29 |
| Total | 75 |

By tone, counting row 10 once under each tone it can take: `success` 12 sites, `failure` 22.

One call is added where none exists: `features/accounts/MagicLinkConfirmView.vue` raises `notify` with `success` and "You are signed in." after `await resetSession()` (which clears notices) and before `followNext()`.

Rows 9 and 19 and the added magic-link notice are raised just before `followNext()`. They show when the return path is inside the app. When the return is the authorization resume path, `followNext()` loads a full page and the notice is lost, as the spoken message is today. A sign-in that returns from an external provider also reloads the page with no outcome marker, so it stays silent (Risks).

## Decisions

### 1. A New Module, `shared/notices.ts`; `announce()` Stays As It Is

`notify()` lives in a new `src/frontend/src/shared/notices.ts`, which holds the list of showing notices and calls `announce()` for the spoken part. `announcer.ts` keeps its one job and its API, so the 42 call sites that stay need no edit and the two test harnesses keep their reset. Alternative: add `notify()` to `announcer.ts`; rejected because the file would then hold two kinds of state (a live-region string and a notice list) under a name that describes one.

### 2. The Stack Is A Shell Component Outside The Routed View

`src/frontend/src/app/NoticeStack.vue` is rendered by `AppShell.vue` after `main`. It is not under `RouterView` and not keyed by `sessionViewGeneration`, so a route change, a redirect, and a remount for a new user leave it mounted. That is the whole mechanism for "a notice shown after a redirect": the notice list is module state in `shared/notices.ts`, the same shape as the live region's `message` ref. Features import `notify` from shared code; only the shell imports the component, which the boundary rules already allow.

Alternative: pass the message through the route (a query parameter or history state, as the sign-in reason does); rejected because every redirecting call site and every landing view would need code, and a query parameter would put message state in a shareable address.

### 3. Spoken Once Through The Existing Live Region; The Stack Is Not Live

The visible stack carries no live-region role. `notify()` hands the text to `announce()`, so the one polite live region that has been tested with these messages speaks them, and a notice appearing in the page speaks nothing. Alternative: make the stack itself `role="status"` and drop the hidden region; rejected because a live region that also holds buttons is read inconsistently, removing a notice can be re-read, and the 42 remaining `announce()` calls would still need the hidden region.

A unit test asserts no element in the stack has `aria-live`, `role="status"`, or `role="alert"`, and that one `notify()` sets the live region's text exactly once.

### 4. Classify By Whether The Page Already Shows It

A message becomes a notice only when it is an outcome or a failure and nothing visible on the page says it (owner decision 1). Call Site Classification applies that to all 75 sites. The rule for later code is the same and goes in the guide: a view that shows its own message calls `announce()` beside it, or uses its own `role="status"` region; a message with no home on the page, or one that must outlive the view, calls `notify()`.

### 5. `settle()` Raises The Notices For Deck Changes; Undo Does Not Go Through It

`settle(outcome, success, failure)` in `features/decks/queries.ts` keeps its shape. `success` widens from `string` to `string | DeckSuccess`, where `DeckSuccess` is `{ text: string; undo?: () => Promise<void> }`; a success with `undo` is raised under the key `deck-undo`, and a success without one first withdraws any Undo with `dismissNoticesWithPrefix('deck-undo')`, so an add from search or a commander change withdraws an Undo made for the deck as it was before. The call sits in the context's `store()` and `refetch()`, which `settle()` uses, so a saved import and a deck read again after a conflict withdraw it too. The context also watches the deck on screen and withdraws the Undo whenever its `deckFingerprint` differs from the one `store()` last wrote, which covers a read the query library starts by itself (window focus, reconnect) that brings back a deck changed elsewhere. Its four `announce()` calls become `notify()` calls (rows 43 to 46). `DeckSearchPanel.vue` and `DeckCommanderSlot.vue` keep passing a string and need no edit to their `settle()` calls.

An Undo's own answer is not passed to `settle()`. `settle()` raises an unkeyed "The deck changed while saving. Try again." on a conflict and hands a validation problem back to its caller, and neither fits an Undo: "Try again" has nothing to retry once the Undo notice is gone, and the result must replace the Undo notice under its key. `DeckCanvas.vue` handles an Undo's answer itself (Undo, Rules).

### 6. Undo Is Built By The Component That Made The Change, And Leaves With It

`DeckCanvas.vue` captures what it needs before the request (the entry's section, card, print, and copies) and passes an `undo` function to `settle()`. The canvas withdraws its Undo notice and any Undo result when it unmounts (`dismissNoticesWithPrefix('deck-undo')` in `onBeforeUnmount`), so Undo is offered only while the deck that made it is on screen: leaving the deck, a remount for a new user, and the deck turning into a problem state all withdraw it. A change answered after the canvas unmounted raises its success without Undo, and an Undo answered after it raises no result. Alternative: let Undo work from any page; rejected because the function would run against a deck context that no longer exists, and an Undo for a deck the reader has left is hard to trust.

All Undo notices share the one key `deck-undo`, so at most one shows: Undo reverses the last removal or copies change in this deck. Alternative: one key per card; rejected because a notice with Undo stays until dismissed, so removing five cards would leave five notices on a phone.

### 7. One New Layer Token; No Other Token

`--layer-notice: 50` joins the foundations block and the guide's Layers table together. Every other value the component needs is an existing token. Width, inset, and the safe-area offset are layout sizes, which the foundations check does not govern.

### 8. Requirements Go To Two Capabilities

The component's behaviour (placement, tones, timing, dismissal, assistive technology) is a design rule and goes to `frontend-design-system`, which the last change set up to take such rules. What the application must make visible, the link actions, and Undo are application behaviour and go to `vue-frontend-application`. Both are ADDED requirements. No existing requirement is MODIFIED: "MUST be announced" stays true, and the three quoted messages keep their text.

### 9. One Test Setup File Clears Notices

Notices are module state, and 15 test files mount views that raise them. `src/frontend/src/testSetup.ts` registers `afterEach(clearNotices)` and `vite.config.ts` names it in `test.setupFiles`, so no test file needs its own reset and a new one cannot forget it. The two harness resets of the announcer stay as they are. Alternative: add a reset to each test file; rejected because the list goes stale with the next test.

### 10. One Build Branch, Two Parallel Parts

Groups 2 and 5 are built on `change/show-action-notices/a`. Groups 3 and 4 touch disjoint files and may run beside each other on `change/show-action-notices/b` and `change/show-action-notices/c`, cut from the build branch after group 2 and merged back into it. Only the build branch merges to `main`, after one `pnpm validate`.

## Link Actions

A success notice may carry one link. Both targets exist in `src/frontend/src/features/collection/index.ts`.

| After | Notice | Link | Target |
| --- | --- | --- | --- |
| Saving the add-print dialog on a catalog page (`CatalogPrintAction.vue`), with "Save" or "Save and add another" | Card created successfully. | View In Collection | `{ name: 'collection-card', params: { id } }` (`/cards/:id`), with the id of the group the create answered |
| Creating a card by hand (`CollectionFormView.vue`, not an edit) | Card created successfully. | View Card | The same route, with the created group's id |

No other notice carries a link, because each other outcome already lands on the page that shows the result: an import and a hand-made card land on `/cards`, an edit returns to the card or the list, and a created or updated deck lands on the deck. A link is a `RouterLink`, so it opens in a new tab and shows its address like any link.

## Undo

Undo is one button on a success notice. A notice with Undo is not timed: it stays until the reader dismisses it, a later Undo notice or an Undo result replaces it, or the canvas unmounts (Open Question 1).

### Included

| Action | Notice | Undo Call | Why It Is Exact |
| --- | --- | --- | --- |
| Remove a card from a deck (`DeckCanvas.vue`, after the confirm dialog) | Removed {name} from the deck. | `putDeckEntry(deckId, { section, oracleCardId, catalogPrintId, quantity })` with the removed entry's four values | A deck entry is those four values (`DeckEntryResponse` in the generated schema, `DeckEntryRow` on the server). The canvas orders cards by name, so no position is lost. The entry returns with a new id, which nothing on screen shows. |
| Change a card's copies (`DeckCanvas.vue`, "Add one copy" or "Remove one copy" in the card menu) | {name}: {n} copies. | `updateDeckEntry(deckId, entryId, previousQuantity)` | The call sets one number on the same entry. |

### Rules

- **Key.** Every Undo notice and every Undo result uses the key `deck-undo`. A later removal or copies change replaces the earlier Undo notice, so one shows at a time and Undo reverses the last change. Any other deck success that passes through `settle()` (an add from search, a commander set or removed) withdraws the Undo notice with `dismissNoticesWithPrefix('deck-undo')`, called from the deck context's `store()` and `refetch()` and from its watcher of the deck on screen: an Undo kept past such a change could write stale copies over the newer ones.
- **No Undo without a catalog card.** An entry whose `card` is `null` ("Card details unavailable") is removed with a plain timed success notice, because the server's add call refuses a card the catalog no longer has.
- **Pressing Undo.** If the canvas is `busy`, the press raises the existing busy message as a `failure` and the Undo notice stays. Otherwise the canvas sets `busy`, the button is `aria-disabled` and keeps its label, and the canvas sends the Undo call. It clears `busy` when the call answers and handles the answer itself, without `settle()`:
  - **Success:** store the answered workspace; raise a timed `success` with no action under the key: "Restored {name} to the deck." or "{name}: back to {n} copies."
  - **Conflict (`deck-conflict`):** refetch the workspace; raise a `failure` under the key with the conflict text under Message Text. Undo is not offered again, because the deck is no longer the one the Undo was made for.
  - **Validation, payload, or any other problem:** raise a `failure` under the key with the failure text under Message Text. A validation problem's own field messages are not shown: they name request fields the reader never filled in.
  - **Entry gone (`deck-item-not-found`, copies only):** refetch; raise the existing card-gone message as a `failure` under the key.
  - **Deck gone or decks unavailable (`not-found`, `decks-unavailable`):** `context.replace(problem)`; the workspace shows its problem state, the canvas unmounts, and the Undo notice is withdrawn with it. No notice is raised.
- **Expiry.** Undo is offered until Dismiss, until a later removal or copies change replaces its notice, until any other deck change succeeds, until the deck is read again through the deck context, until the deck on screen differs from what this tab last stored, until the canvas unmounts, and until the signed-in user changes.
- **No redo.** A result notice carries no action.
- **The confirm dialog stays.** Card removal still asks first (Assumptions).

### Excluded

| Action | Reason | Later Change |
| --- | --- | --- |
| Delete a collection entry | Owner decision 2: it needs backend work | Collection Lookup And Quick Add |
| Delete a deck | Owner decision 2: it needs backend work | Deck Builder Loop |
| Remove a commander | Not exact. Designating the commander again restores the card, print, and role, but the server gives it the last position, so a deck with two commanders comes back in a different order | Deck Builder Loop |
| Set a card as commander | Not one call. The server deletes every entry of that card in every section when it designates; reversing it is a commander removal and one add per deleted entry, and a failure part-way leaves the deck in a third state | Deck Builder Loop |
| Add a card to a deck from Add Cards | Reversible with the same two calls, but not one of the owner's named cases (Open Question 4) | Deck Builder Loop |
| Save a deck import, save a collection import | No existing call restores the earlier contents | None planned |
| Save a card or a deck form | The edit form is one step away and shows what was saved | None planned |
| Unlink a sign-in method | Linking again needs a round trip to the provider | None planned |

## Interfaces

### Group 2 Produces

`src/frontend/src/shared/notices.ts`:

```ts
export type NoticeTone = 'success' | 'failure'
export type NoticeAction =
  | { kind: 'link'; label: string; to: RouteLocationRaw }
  | { kind: 'undo'; run: () => Promise<void> }
export interface NoticeOptions {
  tone: NoticeTone
  text: string
  action?: NoticeAction
  /** Replaces a showing notice with the same key. */
  key?: string
  /** A success that stays until dismissed. A failure and a notice with Undo always stay. */
  stays?: boolean
}
export interface ActionNotice extends NoticeOptions {
  id: number
  /** Whether the stack removes it by itself. */
  timed: boolean
}
export const noticeLifetimeMs = 5000
export const linkNoticeLifetimeMs = 10000
export const maxTimedNotices = 3
export const notices: DeepReadonly<Ref<ActionNotice[]>>
/** Shows the notice and speaks it once; returns its id. */
export function notify(options: NoticeOptions): number
export function dismissNotice(id: number): void
export function dismissNoticesWithPrefix(keyPrefix: string): void
export function clearNotices(): void
```

- The exported type is `ActionNotice`, not `Notice`: `features/playtest/PlaytestView.vue` already has a local `Notice` interface.
- `notify()` applies the Stack Rules, computes `timed` (a `success` with no Undo and without `stays`), and calls `announce()` with the text plus the action sentence. The label of an Undo action is the constant "Undo".
- `clearNotices()` empties the list and speaks nothing; `shared/session.ts` calls it from `dropUserMemory()`.
- The module imports only `vue`, the `vue-router` type, and `@/shared/announcer`.

`src/frontend/src/app/NoticeStack.vue`: no props and no events. It renders `notices`, owns the timers, the pause rules, Escape, focus on removal, and the scroll padding, and carries `data-testid="notice-stack"`. Each notice carries `data-tone`.

`src/frontend/src/testSetup.ts` registers `afterEach(clearNotices)`; `src/frontend/vite.config.ts` lists it under `test.setupFiles`.

### Groups 3 And 4 Consume

`notify`, `dismissNoticesWithPrefix`, and the classification tables. They do not edit `shared/notices.ts`, `NoticeStack.vue`, `AppShell.vue`, `testSetup.ts`, or `styles.css`.

### Group 5 Produces

`src/frontend/e2e/support/fixtures.ts` gains `noticeStack(page)` (the region named Notices) and `dismissNotices(page)` (presses each Dismiss button), in task 5.1.

### Spoken Text That Changes

The live region's text changes at exactly these sites, so the tests that assert it change with them (tasks 3.4, 4.3, 4.4, and 5.2 name the files):

| Site | Spoken Today | Spoken After |
| --- | --- | --- |
| Manual create (row 31) | Card created successfully | Card created successfully. View Card is available in Notices. |
| Edit (row 31) | Card updated successfully | Card updated successfully. |
| Add-print dialog (row 41) | Card created successfully | Card created successfully. View In Collection is available in Notices. |
| Card removal (row 43) | Removed {name} from the deck. | Removed {name} from the deck. Undo is available in Notices. |
| Copies change (row 43) | {name}: {n} copies. | {name}: {n} copies. Undo is available in Notices. |

Every other converted site speaks the text it speaks today.

## Review Focus

- **Spoken once.** For every converted call site: one press, one live-region text, no second announcement from the stack. Sites that keep `announce()` beside their own visible message are unchanged.
- **No duplicate visible message.** Each of the 29 "the page already shows it" rows still has that visible message; none was converted. Row 12 is the one place a notice and the inline session notice can show together, and the two say different things.
- **After a redirect.** Rows 5 to 9, 16, 19, 28, 29, 31, 36, and 56: the notice is on screen on the page the redirect lands on.
- **Timer rules.** Hover, focus, a hidden document, and an open dialog each hold a timed notice; a failure and a notice with Undo never leave by themselves, and the cap never removes one.
- **Focus.** Dismissing by keyboard never drops focus to the page body. A notice never takes focus on arrival, so the existing focus moves (to the next row after a delete, to a heading after a redirect) are unchanged.
- **Undo is exact.** After Undo of a removal the deck's fingerprint-relevant content (section, card, print, copies) equals what it was. No Undo is offered for an entry without a catalog card. No Undo outlives the canvas or the signed-in user. An Undo's conflict and validation answers follow the Undo rules, not `settle()`.
- **Browser tests still pass for the right reason.** A notice at the bottom of a 390 pixel screen can cover a control a test presses next. Tests dismiss through the Dismiss button; none hides the stack with injected styles.

## Risks / Trade-offs

- [A fixed notice covers content at the bottom of the screen, most on a phone] → at most three timed notices; timed ones leave; every one has Dismiss; the page's scroll padding grows by the stack's height so a focused control scrolls clear; a browser check asserts it at 390 pixels.
- [A keyboard or screen reader user cannot reach Undo in time (WCAG 2.2.1)] → a notice with Undo is not timed; the spoken text names the Notices region, which is a landmark; Tab reaches it after the page content.
- [Notices that stay pile up] → one Undo notice per deck at a time; an identical failure replaces itself; the stack scrolls inside the viewport; every notice has Dismiss.
- [The add-print dialog's notice is raised while the dialog is still open] → the notice shows under the backdrop for the moment the close takes; its timer does not run while the dialog is open; a unit test covers the order.
- [A sign-in notice is lost on the authorization resume path] → that return is a full-page load; the requirement is scoped to an in-app return.
- [A notice raised while a dialog is open is inert and dimmed] → no converted call site raises one before its dialog closes, and no timer runs under an open dialog.
- [Repeated copies changes flood the stack] → one Undo notice, replaced in place.
- [A failure that stays follows the reader across pages, including the mild ones such as the busy message] → it says what failed, it is dismissible with one press, an identical one never shows twice, and it clears with the user.
- [Existing browser tests slow down or fail because a notice intercepts a press] → group 5 runs the whole suite and fixes each case by dismissing in the test.
- [The initial JavaScript grows] → the component and module are small and add no dependency; `pnpm run frontend:check` holds the 256,000 byte budget.
- [A provider sign-in still says nothing] → the page reloads from the provider with no outcome in the address. Showing "You are signed in." there needs a marker from the server. It is not in this change; the guide lists it as a gap.
- [Operator wording shows in three notices] → Open Question 3.
- [An Undo outlives the deck it was made for] → the deck context withdraws it whenever it stores an answered workspace for the deck on screen or reads the deck again (`store()` and `refetch()` in `features/decks/queries.ts`), which covers a saved import, a stale import, a conflict, a card that is gone, and the catalog check; the canvas withdraws it on unmount. A read the query library starts by itself (a refetch on window focus or reconnect) does not pass through `store()` or `refetch()`, so the context watches the deck on screen and withdraws the Undo when its `deckFingerprint` differs from the one this tab last stored; a read that brings back the same deck keeps it. The check is needed because the deck calls send no version and the server answers `deck-conflict` only for write contention, so a stale Undo would be written without complaint. One gap stays: a deck changed elsewhere that has not been read again in this tab still takes the Undo.
- [A deck change answered after the route moved to another deck] → an answered workspace is stored under its own deck's key, never the key of the deck on screen, and a late Undo answer refreshes and replaces nothing. `settle()` keeps one narrow race: a conflict, a missing card, or a gone deck answered after the route moved refetches or replaces the deck now on screen, because a problem does not carry the deck it was for. Closing it means passing the deck's id through every `settle()` caller; it is left for the Deck Builder Loop.
- [A later deck success removes an Undo result early] → results share the key `deck-undo` (Undo, Rules), so the "Restored…" notice leaves when the next deck change succeeds. It is a timed notice already spoken once; a separate key would stop the result replacing the Undo notice, so the design keeps one key.

## Open Questions For The Owner

Each question lists the options, the recommendation the plan is written to, and what changes if the owner chooses otherwise.

1. **How does a reader without a pointer reach Undo? (An accessibility choice.)** The stack follows the page content, so a keyboard or screen reader user needs more than ten seconds to reach it. WCAG 2.2.1 asks that a time limit be adjustable.
   - (a) A notice with Undo is not timed. It stays until dismissed, until a later removal or copies change replaces it, until any other deck change succeeds, or until the deck leaves the screen. **Recommended.**
   - (b) It leaves after ten seconds, as a notice with a link does. The reverse action is still on the page, but the exact Undo is out of reach for many readers.
   - (c) Focus moves to the Undo button when the notice appears. This breaks the focus moves the removal flow already makes and tests.
   - If not (a): the Tones table, the Action Notice Timing requirement, and task 2.2 change.
2. **Two tones or three?** The owner named successes and failures. Some messages are neither: the busy message, the list-changed message, and the card-gone message (a press was not applied), and an account switch or the console closing (the page changed, nothing failed).
   - (a) Two tones, success and failure, with "stays until dismissed" as a property. Not-applied messages are failures and stay; page-change messages are successes that stay. **Recommended:** no message was found that needs a third look, and two tones match the owner's words.
   - (b) A third, neutral tone for both groups, timed unless marked to stay.
   - The cost of (a): "Another change is still saving. Try again in a moment." stays until dismissed.
   - If (b): the tone type, the Tones table, rows 10, 28, 45, 49, 51, 53, 61, and 65, and the Placement requirement change.
3. **Do three notices keep their operator wording?** Rows 7 and 8 say "Ask an operator to grant analytics access." and row 19 says "The external identity was linked…". Decision record 0008 asks for copy any signed-in user can act on.
   - (a) Keep the text in this change. **Recommended:** the wording is not new to the eye. `AnalyticsPanel.vue` already shows "Ask an operator to grant access" on the collection page and `externalOutcome.ts` already shows "The external identity was linked to your account." in settings; the denial text is quoted by the Analytics Dashboard Experience requirement and by `docs/architecture.md`. Rewording the notices alone would leave the same idea worded two ways, and the guide already lists operator wording as a gap.
   - (b) Reword now, in all places: the two denial rows, row 19, the analytics panel, and the settings outcome. Proposed text: "Analytics are not turned on for your account yet. Ask whoever runs this Grimoire to turn them on." and "{Provider} is now linked to your account, and you are signed in."
   - If (b): a MODIFIED Analytics Dashboard Experience requirement, edits to `shared/session.ts`, `AnalyticsPanel.vue`, `externalOutcome.ts`, `ExternalApprovalConfirmView.vue`, their unit and browser tests, and `docs/architecture.md` (shared with the `building` change `track-and-shorten-validation`), and one more task in group 3.
   - The plan reviewer recommended (b) for the three notice messages; this plan recommends (a) for the reasons above. The owner decides.
4. **Does adding a card from Add Cards get Undo?** It was not one of the named candidates, and it is exact: remove the new entry, or set the earlier copies back when the add replaced them.
   - (a) Not in this change. **Recommended:** it keeps this change to the two named cases, and Deck Builder Loop rebuilds the add flow.
   - (b) Add it now.
   - If (b): `DeckSearchPanel.vue` passes an `undo` to `settle()`, the Deck Card Undo requirement gains a scenario, and group 4 grows by one task and its tests.
5. **Does every copies change show a notice?** The card already shows its new count.
   - (a) Yes, with Undo, replacing the earlier Undo notice. **Recommended:** it is the owner's named candidate, it is exact, and one notice shows at a time.
   - (b) No notice for a copies change; the count on the card is the confirmation, and the menu's other item reverses it.
   - If (b): the copies row leaves Undo, row 43 stays spoken only for that call site, and one scenario is removed.

### Assumptions

Choices made without asking. The first two follow from the owner's decisions; the plan reviewer and the owner may overturn any of them:

- Access and load-failure redirects (rows 5 to 8 and 29) are failures, so they stay until dismissed (owner decision 3).
- Card removal keeps its confirm dialog. Removing a confirmation is outside "notices now, plus Undo" (owner decision 2); Deck Builder Loop may revisit it.
- A notice with a link lasts ten seconds instead of five, because the reader has to read it and reach the link. Its target is always reachable from the navigation as well.
- A magic-link sign-in gains "You are signed in." as a success notice, because the brief lists sign-in results and nothing says it today.
- The two collection success messages gain a full stop. No other existing text changes.
- One Undo notice shows at a time, for the last deck change.
- The region is named "Notices" and the dismiss control "Dismiss"; no other control in the app uses either word today.
- No decision record is added: the rules live in the two specs and the guide, and nothing here is a costly or hard-to-reverse choice.

## Later Changes

The owner's order on 2026-12-05. What this change leaves for each:

1. **Visible Feedback** (this change).
2. **Navigation And Home.** The leave-page guard on `shared/unsavedWork.ts`; a signed-in outcome after a provider sign-in, if the owner wants one.
3. **Collection Lookup And Quick Add.** Undo for deleting a collection entry, with the backend work it needs; any notice the quick-add flow needs.
4. **Deck Builder Loop.** Undo for deleting a deck, for commander changes, and for adding a card; whether card removal still asks first; Undo for more than the last change.
5. **Goldfish And Export.** A confirmation before leaving a live playtest.
6. **Analytics That Answers Questions.** Nothing from this change.

The mapping of the leave-page guard and the playtest confirmation to changes 2 and 5 is this plan's reading of the roadmap, not an owner decision. Merging the inline notice patterns, a danger button, and rewording messages stay open audit findings, carried by whichever change touches the same code.

## Evidence

Each group records its runs here as it closes.

### Group 2

Run on the build branch `change/show-action-notices/a` on 2026-12-05:

- `pnpm --filter @grimoire/frontend exec vitest run src/shared src/app`: passed, 28 files and 1,272 tests. That includes `notices.test.ts` (15), `NoticeStack.test.ts` (25), and three new cases in `app/session.test.ts`.
- `pnpm run frontend:check`: passed (contract, lint, boundaries, type check, 66 test files and 1,961 tests, dev proxy, build, bundle budgets). Initial JavaScript: 69,518 of 256,000 gzip bytes.
- `pnpm check:naming`: no hits. `pnpm check:write-set`: every committed path is inside the declared set. `pnpm run check:docs` and `pnpm run check:openspec`: passed.
- Each test was seen to fail first: the two new modules did not resolve; the ordered setup cases failed with no setup file; `palette.test.ts` and `foundations.test.ts` rejected `var(--layer-notice)` before the token existed, and `designSystemGuide.test.ts` rejected the token before its guide row; the user-change case fails without `clearNotices()` in `dropUserMemory()`. `designSystemGuide.test.ts`, `foundations.test.ts`, and `palette.test.ts` pass with no edit.
- `notices.test.ts` reads the real live region text instead of a mock of `announce()`, because the setup file loads `shared/notices.ts` before a test file's mock applies.
- The stack sets `scroll-padding-bottom` on the root element from script (the distance from its top edge to the bottom of the viewport), so `styles.css` gains only the token.
- A keyless repeat replaces any showing notice with the same tone and text, keyed or not.
- Task 2.5 is open for one assertion. Its user-change case proves that a notice raised for the user before is gone and that the change's message is spoken after the clear. The change's own notice cannot show until row 10 is converted, which is task 3.1.
- `noticeStack(page)` and `dismissNotices(page)` in `src/frontend/e2e/support/fixtures.ts` are listed under Group 2 Produces and are task 5.1. Group 2 did not add them.

### Group 3

Run on 2026-12-05 on the build branch `change/show-action-notices/a`, not on a part branch `b`: the implementer was held to the build branch's worktree, and group 4 had not started, so nothing ran beside it.

- `pnpm --filter @grimoire/frontend exec vitest run src/app src/shared src/features/accounts src/features/admin src/features/analytics src/features/collection`: passed, 36 files and 1,398 tests.
- `pnpm run frontend:check`: passed (contract, lint, boundaries, type check, 66 test files and 1,977 tests, dev proxy, build, bundle budgets). Initial JavaScript: 69,826 of 256,000 gzip bytes.
- `pnpm check:naming`: no hits. `pnpm check:write-set`: every committed path is inside the declared set. `pnpm run check:docs` and `pnpm run check:openspec`: passed.
- Each test change was seen to fail before its conversion: 26 cases for the session rows, 4 for accounts, 7 for admin and analytics, and 10 for collection.
- Converted to `notify()`: rows 5 to 10, 12, 13, 15, and 16 in `shared/session.ts`; row 19; row 28 (`success`, `stays`); row 29; rows 31, 36, 41, and 42. The magic-link view gained its one call, after `await resetSession()`. `changeMessage()` became `changeNotice()`, which returns the tone and whether the notice stays with each of the five texts.
- `grep -rn "announce(" src/frontend/src/shared/session.ts src/frontend/src/features/accounts src/frontend/src/features/admin src/frontend/src/features/analytics src/frontend/src/features/collection | grep -v "\.test\."` returns 21 lines, each a Stays row: `shared/session.ts` rows 11 and 14; `SettingsView.vue` rows 21 to 24; `ExternalApprovalConfirmView.vue` rows 17 and 18; `MagicLinkConfirmView.vue` row 20; `LogInView.vue` rows 25 and 26; `EmailChangeConfirmView.vue` row 27; `CollectionFormView.vue` row 30; `CollectionImportView.vue` rows 32 to 35 and 37 to 40. The admin and analytics features hold no `announce(` call any more.
- The spoken text changed at the three sites the Spoken Text That Changes table lists for this group (manual create, edit, add-print dialog) and nowhere else.
- Task 2.5 closed with task 3.1: after a user change the earlier notices are gone and the change's own notice shows alone.
- Task 3.2 named the magic-link cases of `features/accounts/accounts.test.ts`. The sign-in flow is tested through the shell in the magic-link confirmation cases of `app/session.test.ts`, so the notice cases went there and the task text was corrected. `accounts.test.ts` gained a source check: only the two sign-in confirmation views call `notify(`, once each (the group 3 review widened it to every non-test source in the feature, and dropped its order case in favour of the behavioural case in `app/session.test.ts`). That check is how rows 21 to 24 and 27 are held to no notice, because `app/settings.test.ts` is outside the write set; rows 17, 18, 20, 25, and 26 are also asserted by behaviour.
- `AnalyticsDashboardView.test.ts` renders the routed view without the shell, so it asserts the notice in the store, not in the document.
- No browser test was changed. The browser assertions on the three changed spoken texts are group 5's (task 5.2) and fail until then.

### Group 4

Run on 2026-12-05 on the build branch `change/show-action-notices/a`, after group 3 and not on a part branch `c`: the groups were built in sequence in the build branch's worktree. The figures below include the group 3 review fixes, which were committed after task 4.5.

- `pnpm --filter @grimoire/frontend exec vitest run src/features/decks`: passed, 5 files and 135 tests.
- `pnpm --filter @grimoire/frontend exec vitest run src/shared src/app src/features/decks src/features/accounts`: passed, 34 files and 1,438 tests.
- `pnpm run frontend:check`: passed (contract, lint, boundaries, type check, 66 test files and 2,009 tests, dev proxy, build, bundle budgets). Initial JavaScript: 69,839 of 256,000 gzip bytes; decks: 27,468 of 122,880.
- `pnpm check:naming`: no hits. `pnpm check:write-set`: every committed path is inside the declared set. `pnpm run check:docs` and `pnpm run check:openspec`: passed.
- Each test change was seen to fail before its code: 9 cases for `settle()` (task 4.1), 14 for the remaining sites (4.2), 10 for Undo of a removal (4.3), 10 for Undo of a copies change (4.4), and 9 for withdrawal (4.5). The user-change case of task 4.5 passed when written, because `dropUserMemory()` has cleared every notice since group 2.
- Converted to `notify()`: rows 43 to 46 in `queries.ts`; rows 47 to 50 in `DeckCanvas.vue`; rows 51 and 52 in `DeckCommanderSlot.vue`; rows 53 to 55 in `DeckListView.vue`; row 56 in `DeckFormView.vue`; rows 61 and 65 in `DeckImportPanel.vue`. `DeckSearchPanel.vue` was not edited: it still passes strings to `settle()`.
- `grep -n "announce(" src/frontend/src/features/decks/*.vue src/frontend/src/features/decks/*.ts src/frontend/src/features/decks/testing/*.ts | grep -v "\.test\.ts"` returns 10 lines. Nine are Stays rows: `DeckFormView.vue:192` is row 57 (its only line); in `DeckImportPanel.vue`, line 58 is row 58, 127 is row 59, 164 is row 60, 178 is row 62, 215 is row 63, 228 is row 64, 239 is row 66, and 252 is row 67. The tenth is the reset in `testing/harness.ts:36`.
- The spoken text changed at the two sites the Spoken Text That Changes table lists for this group (card removal and copies change) and nowhere else. The add and commander assertions are unchanged.
- The deck tests render the routed view without the shell, so they assert notices in the store and press Undo by calling the notice's `run`, as the stack does. The stack's own handling of a pending Undo is covered in `app/NoticeStack.test.ts`.
- Task 4.3 was ticked with task 4.5: its case that a gone or unavailable deck leaves no notice is true only once the canvas withdraws the Undo notice when it unmounts.
- One addition beyond the listed cases, for Decision 6: a removal or copies change answered after the canvas unmounted raises its success without Undo, and an Undo answered after the canvas unmounted raises no result. Without it a notice under `deck-undo` could arrive after `onBeforeUnmount` had run and stay with no canvas to withdraw it. Two cases cover it.
- No browser test was changed. The browser assertions on the two changed spoken texts are group 5's (task 5.2) and fail until then.

### Group 5

Run on 2026-12-05 on the build branch `change/show-action-notices/a`, after the group 4 review fixes. Browser tests ran against the release build in the disposable stack the suite's global setup builds and removes.

- `pnpm exec playwright test <the eleven changed spec files> --trace off` from `src/frontend`: 652 passed, none failed or skipped, in both projects. By file, per project (`mobile-390` and `desktop-1440` each): `accessibility-matrix` 222, `accounts` 9, `admin` 6, `admin-analytics` 7, `analytics-dashboard` 9, `collection-analytics` 5, `collection-journeys` 8, `decks-accessibility` 18, `decks-journeys` 26, `external-approval` 5, `shell` 11.
- `decks-accessibility` and `decks-journeys` were also run twice over with `--repeat-each 2`: 176 passed.
- `pnpm run frontend:check`: passed (contract, lint, boundaries, type check, 66 test files and 2,015 tests, dev proxy, build, bundle budgets). Initial JavaScript: 69,846 of 256,000 gzip bytes; decks: 27,511 of 122,880.
- `pnpm check:naming`: no hits. `pnpm check:write-set`: every committed path is inside the declared set. `pnpm run check:docs` and `pnpm run check:openspec`: passed.
- Task 5.7 and task 5.9 stay open: the whole browser suite was not run here. The fourteen spec files this group did not change (`api-docs`, `authorize-continue`, `catalog-journeys`, `catalog-states`, `documentation-client`, `external-identities`, `glossary`, `glossary-accessibility`, `playtest-accessibility`, `playtest-journeys`, `rate-limit`, `rules-support`, `settings`, `theme`) are left to the whole-change gate.
- No existing test needed `dismissNotices(page)`: in the eleven files run, no notice intercepted a press an existing test makes. The helper is used by the new staying-notice and four-failure cases only.
- One existing row failed once before a fixture change: the deck conflict row ran axe while the conflict notice was still fading in, and axe read its Dismiss button as low contrast in the light palette (3 of 6 runs of that row). `expectAxeClean` now waits until no notice is fading before it measures. With that wait the row passed in every later run.
- `noticeStack(page)` matches the region name exactly: a deck named "Matrix Notices" is also a region whose name contains "Notices".
- Added to `e2e/support/fixtures.ts`: `noticeStack`, `dismissNotices`, and `expectStayingNotice` (shown, still shown ten seconds later, removed by Dismiss), which task 5.3 uses for the two denials and the analytics load failure.
- Task 5.2's accounting grep was run; every line it returns is a changed assertion, a visible-notice assertion, a unit test of the text, the no-Undo case, or the unrelated import preview text.
- New browser cases: `shell.e2e.ts` holds timing, hover, focus, Escape and focus return, four failures, placement at both widths, and reduced motion; `decks-journeys.e2e.ts` holds Undo of a removal after fifteen seconds and a reload, Undo by keyboard alone from the card menu, Undo after two copies changes, and no Undo after leaving the deck; the two accessibility files hold a failure notice (both denial rows), a success with a link held by focus, a success with Undo with focus rings and the last page control clear of the stack, and four notices, in all three colour schemes.
- `docs/design/design-system.md`: Action Notices added under Component Conventions; the Notices and Announcements bullets name both paths; the transition count is six; Feedback And Safety lists the gaps that remain.

### Group 6: Whole-Change Gate

The gate passed on the third run, on 2026-12-06 (last bullets).

- The first gate run, on 45112438, had lanes frontend (901 browser tests passed, 1 skipped) and stack passing and lane dotnet failing on one integration test, `JobRecoveryPostgreSqlTests.Case19AttemptOnAnotherCheckedInInstanceIsNotRescued(claim: "recovering")` with `System.TimeoutException: worker-a did not check in` (7,216 tests, 1 failed, 12 skipped).
- The change touches no backend or test-project file. The same test timed out once on the previous change's first gate run on 2026-12-05 and passed on re-run.
- Whole-change review, round 1: each test change was seen to fail before its code. `DeckWorkspaceView.test.ts` gained three cases (a deck read again by the query library that changed withdraws Undo; one that did not change keeps it and Undo still restores; the second of two removals is the one Undo puts back). `NoticeStack.test.ts` gained seven (a pointer dismissal that leaves the pointer over nothing releases the other timers; the hold stays while the stack is still under the pointer; a click on a notice's link with Ctrl, Meta, Shift, Alt, or the middle button keeps the notice; the plain click that dismisses it was covered already).
- jsdom limit: `:hover` never matches there, so the still-under-the-pointer case spies on `matches`. The real pointer path is covered only as far as the hover step of `shell.e2e.ts`.
- `pnpm run frontend:check`: 66 files, 2,025 tests passed; the initial bundle is 69,949 of 256,000 gzip bytes. Naming, lint, typecheck, `check:docs`, `check:openspec`, and `check:write-set` pass.
- `pnpm exec playwright test e2e/collection-journeys.e2e.ts e2e/shell.e2e.ts --trace off` from `src/frontend`: 38 passed. The manual-create journey now follows View Card to the new card with focus on its heading; the four-failures journey builds its server error from a real problem body.
- The second gate run, on 11393dd1 on 2026-12-05, failed in two lanes: lane dotnet on the same integration test (the `claim: "ordinary"` case this time), and lane frontend on one existing test, the dark `workspace rows` case of `decks-accessibility.e2e.ts` in the `mobile-390` project, which timed out on a key press (900 passed, 1 failed, 1 skipped). That spec then passed three times in a row on its own (36 tests each run). During both failed runs another project's training job was loading the machine (a fifteen minute load average of 44 on 14 cores).
- The third gate run, on 11393dd1 on 2026-12-06 with the machine quiet and `main` merged in (already up to date): `pnpm validate` passed in 8m46s. Lane dotnet passed (7,216 tests, none failed, 12 skipped), lane frontend passed (901 browser tests passed, 1 skipped), lane stack passed; `pnpm run frontend:check` passed with 66 files and 2,025 tests. `pnpm check:naming`: no hits. `pnpm check:write-set`: 53 committed changed paths inside the declared set.
- Task 5.7: across the whole browser suite no notice intercepted a press an existing test makes, so no existing test was changed to dismiss one.
- Commits after the third run change only this change's documents.

## Plan Review Evidence

| Round | Reviewer | Material Findings | Changes |
| --- | --- | --- | --- |
| 1 (2026-12-05) | Independent plan reviewer | Seven: the cap could remove a failure; Undo could not be reached in ten seconds without a pointer; tasks called the spoken text unchanged where it changes; the sign-in requirement covered returns that lose the notice; Undo's failure path ran through `settle()`, which contradicts Decision 6; operator wording and a third tone were decided without the owner; notices leaked between tests | The cap counts timed notices only and never removes one that stays; a notice with Undo is not timed, one shows at a time, and the reach path is stated (Open Question 1); a Spoken Text That Changes table, with every test file and string named in the tasks; the requirement is scoped to an emailed-link sign-in with an in-app return, and rows 9 and 19 say when the notice is lost; Undo handles its own answers and sets `busy` (Decision 5, Undo Rules, tasks 4.3 and 4.4); two tones with a `stays` property, with tones and wording as Open Questions 2 and 3; one Vitest setup file (Decision 9). Not taken as recommended: the reviewer advised rewording three messages now; the plan keeps them and puts the choice to the owner, because the same wording is already visible in two other places and is quoted by a main spec and `docs/architecture.md`. Minors taken: the add-print dialog order and a test for it; the magic-link notice after `resetSession()`; the dialog and redirect questions moved to Assumptions; `ActionNotice` type name; four more scenarios; rows 2 and 4 noted for the guide; write set corrected |
| 2 (2026-12-05) | Independent plan reviewer | One: the dialog timer rule differed between the requirement (timers stop under an open dialog) and the design and task 2.2 (a timer restarts only if it ends under one). The seven round-1 fixes were confirmed | An open dialog is a fourth pause condition in the Timers rules, the requirement, its scenario, and task 2.2. Minors taken: `settle()` withdraws the Undo notice on any other deck success, with a test (Undo Rules, Expiry, Open Question 1, task 4.5); the requirement names every way a staying notice leaves; a View Card scenario; tasks 3.4 and 5.2 name the flow for each assertion; the write set lists the shared app test files by name |
| 3 (2026-12-05) | Confirmation pass by the round 2 reviewer | None. No further material findings | Status lines updated |

## Implementation Review

Each review round is recorded as it closes.

| Group | Round | Reviewer | Material Findings | Changes |
| --- | --- | --- | --- | --- |
| 2 | 1 (2026-12-05) | Independent reviewer | None. No material findings | Minors taken: the test setup file imports `shared/notices.ts` inside its hook, so a test's mock of the announcer still binds, and notes the `vi.resetModules()` limit; the comment in `notices.test.ts` says what "once" observes; a neighbouring notice takes focus only from a control that showed the keyboard focus ring, and a pointer dismissal returns focus where it came from (Focus rule updated); a notice that arrives scrolls an overflowing stack to its end; the first notice fades in (`appear`); more cases in `NoticeStack.test.ts` (a replaced notice's fresh timer, a notice raised while the document is hidden, the `main` fallback, the cap removing the notice that holds focus); the keyless-repeat rule pinned by a unit case and a clause in Stack Rules; the e2e fixtures moved from Group 2 Produces to a Group 5 note |
| 2 minors and 3 | 1 (2026-12-05) | Independent reviewer | One. After a pointer dismissal `NoticeStack.vue` focused the place focus came from with a plain `focus()`, which scrolls it into view, so a reader who had scrolled down was moved up the page; and `onFocusOut` kept the place focus came from after focus left to the page body | Fixed: the returned focus passes `preventScroll` on the pointer path, and the origin is forgotten once focus has left the stack for the body (kept when only the window lost focus). Cases added for both. Minors taken: the accounts source check reads every non-test source and its order case is gone; `shared/session.ts` comments say the denials are raised as notices; the group 3 and 4 headers in `tasks.md` say they were built on the build branch; a `NoticeStack.test.ts` case for `appear`; task 5.2 lists the eight stale browser assertions with their new text and a visible check for row 29 |
| 4 | 1 (2026-12-05) | Independent reviewer | One. A saved import stored the new deck without `settle()`, so the Undo notice stayed and a later Undo could put a removed card into the imported deck or write old copies over it | Fixed: the deck context withdraws the Undo in `store()` and `refetch()`, so a saved import, a stale import, a conflict, and a card that is gone all withdraw it; cases added. Minors taken: an answered workspace is stored under its own deck's key, and a late Undo answer after the canvas unmounted refreshes and replaces nothing (cases for deck A to deck B during an Undo and during a copies change); the busy flag clears in `finally`; a case for Dismiss pressed while an Undo is saving; the evidence line for row 58 corrected. Not taken: a separate key for Undo results, which the Undo rules rule out; recorded under Risks with the remaining `settle()` race |
| Whole change | 1 (2026-12-05) | Independent reviewer | One. The design claimed an Undo kept past a read the query library starts by itself would meet a conflict if the deck had changed. It would not: the deck calls send no version and the server answers `deck-conflict` only for write contention, so the stale Undo would be written | Fixed in code: the deck context records the `deckFingerprint` that `store()` last wrote, watches the deck on screen, and withdraws the Undo when they differ; a read that brings back the same deck keeps it. Risks, Decision 5, Undo Rules, and task 4.5 corrected. Minors taken: a second-removal Undo case; a browser click that follows View Card; a notice's link dismisses it only on a plain primary click; the hover hold is checked again when a notice leaves; the four-failures journey uses a real problem body; the status line in `tasks.md`; the guide's operator-wording gap names the three notices |
| Whole change | 2 (2026-12-05) | Confirmation pass by the same reviewer | None. No further material findings | Two test minors left as is: a fixed 50 ms wait in one case, and a middle-button row fired as `click` |
