## ADDED Requirements

### Requirement: Rules Support Experience
The Vue application SHALL show rules support from catalog-management "Card Rules Support Read Model" to every signed-in user, through the generated-client adapter, inside the lazy catalog route group.

- **Navigation:** the application header's Primary Navigation SHALL show a "Rules Support" link to the format overview whenever a user is signed in, with no administrator or product-tier condition.
- **Detail badge and region:** the Oracle detail and print detail routes SHALL show, beside the card name, a link reading "Rules: Verified", "Rules: Covered", or "Rules: Not supported" to a "Rules Support" region of the same page, placed after the Legality section, or after the Release Pending section on a card that has no released gameplay print. Catalog search results SHALL NOT show the badge. The region SHALL show the tier, the assessment as a sentence, the outcome, the catalog blocker, the tier reasons, the blockers, the reasons of each face under that face's name with each excerpt quoted, and the parser version. A stale or not-assessed card SHALL show a fixed explanation and no reasons. Each reason item SHALL carry the stable element id `rules-support-face-<face>-reason-<n>`, where `<n>` is its zero-based position in that face's list. The region SHALL have its own loading, unavailable, and error-with-retry states, and a rules support failure MUST NOT hide the rest of the detail page.
- **Format overview:** `/catalog/mtg/rules-support` SHALL show the provenance and, for each of the thirteen formats in legality-list order, the covered percentage as text, the legal, covered, verified, not-supported, stale, and not-assessed counts, each count except legal linking to the matching card list, and two lists of top blockers, missing capabilities and other blockers, each entry linking to the card list filtered by that blocker. A chart or bar SHALL only repeat figures that are also shown as text.
- **Format page:** `/catalog/mtg/rules-support/:format` SHALL show that format's counts, every blocker in the same two groups, with the rule numbers of capability blockers, status links that mark the current status, a removable blocker filter, and a paged card list whose names link to each card's detail route. The `status`, `blocker`, and `page` values SHALL be router URL state in one canonical form, omitting `not_supported`, an absent blocker, and page one; a link to any status other than `not_supported` SHALL drop the blocker, and any change of status or blocker SHALL drop the page, so no in-app link leads to an invalid filter.
- **Percentages:** a percentage SHALL show one decimal place in the user's locale, "<0.1%" for a nonzero share that rounds to zero, ">99.9%" for a share short of all cards that rounds to one hundred, and a dash for a format with no legal cards.
- **States:** both routes SHALL render loading, results, catalog `absent`, `incompatible`, and `not_ready`, rules-support-unavailable with a fixed explanation for each reason and a keyboard-operable retry for `snapshot_failed`, and unexpected-error states with a keyboard-operable retry, and the format page SHALL also render empty, format-not-found, and invalid-filter states. The loading state SHALL say the counts may take a moment to prepare. The routes SHALL NOT poll or refetch on their own after a failure.
- **Layout:** the routes and the region SHALL meet "Accessible Responsive Baseline", with formats laid out without horizontal scrolling at 390 pixels and long production identifiers wrapping.

#### Scenario: Read a covered card's region
- **WHEN** a signed-in user opens the Oracle detail of a covered card
- **THEN** the page shows the "Rules: Covered" badge linking to the Rules Support region, which states the card is covered and lists no blockers

#### Scenario: Read a verified card's region
- **WHEN** a signed-in user opens the Oracle detail of a verified card
- **THEN** the page shows the "Rules: Verified" badge, and the region states the card is covered and also confirmed by a hand-written check

#### Scenario: Read why a card is not supported
- **WHEN** a signed-in user opens a current, not-supported card whose face reason names `cap.trample` and an unmapped span
- **THEN** the region lists the capability by its taxonomy name and the unmapped span's label with its quoted excerpt, each item carrying its stable element id

#### Scenario: Support is unavailable on a detail page
- **WHEN** the rules support read returns the rules-support-unavailable outcome while the card detail loads
- **THEN** the card detail renders in full, no badge is shown, and the region explains the reason

#### Scenario: Open a format's blocked cards
- **WHEN** a signed-in user selects Rules Support in the navigation, opens a format, selects a top blocker, and refreshes the page
- **THEN** the format page shows the not-supported cards with that blocker, and the URL reproduces the status, blocker, and page after the refresh

#### Scenario: Retry after a failed snapshot build
- **WHEN** the format overview receives rules-support-unavailable with reason `snapshot_failed`
- **THEN** the route explains that the counts could not be prepared and offers a keyboard-operable retry, and makes no further request until the user retries

#### Scenario: Change status while a blocker filter is active
- **WHEN** a signed-in user on a format page filtered by a blocker selects the Covered status link
- **THEN** the URL holds `status=covered` without the blocker or a page, and the page shows the covered cards

#### Scenario: Open an unknown format
- **WHEN** a signed-in user opens `/catalog/mtg/rules-support/unknown`
- **THEN** the route renders its format-not-found state with a link to the overview

#### Scenario: Read the region on a release-pending card
- **WHEN** a signed-in user opens the Oracle detail of a card with no released gameplay print
- **THEN** the Rules Support region follows the Release Pending section

#### Scenario: Check the new routes for accessibility
- **WHEN** Playwright renders the format overview, a format page, and a detail page with its region at 390 and 1440 pixels in light and dark schemes, including the unavailable state
- **THEN** nothing scrolls horizontally and axe reports no serious or critical finding
