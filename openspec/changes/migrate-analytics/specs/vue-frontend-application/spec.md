## ADDED Requirements

### Requirement: Analytics Dashboard Experience

The Vue application SHALL provide the analytics dashboard at `/analytics` in a lazy `analytics` route group that requires a session and the analytics capability.

- **Denial:** an anonymous visitor MUST be sent to sign-in with the return path preserved. A signed-in user whose session status reports no analytics capability MUST be redirected to `/cards` with the announced message "Premium analytics are not enabled for your account yet. Ask an operator to grant analytics access." without a dashboard request. A `403` from the dashboard MUST invalidate the cached session status and apply the same redirect.
- **Load failure:** a `503` or unexpected error MUST redirect to `/cards` with the announced message "Premium analytics could not be loaded right now. Please try again from your collection page."
- **Content:** the page SHALL show, with the reference application's copy, the latest value with its pricing caption and the valuation-freshness line when prices changed after capture, the snapshot window, pricing coverage, today's snapshot status as this load's outcome (`Captured now`, `Refreshed now`, or `Already current`), the history table newest first, the movers and losers tables with their empty messages, the concentration table, and a link back to the collection.
- **Accessibility:** every table SHALL have a caption and header cells, a delta SHALL convey its sign in text and not by color alone, and the page SHALL pass the accessibility matrix in light, dark, and system color schemes.
- **Navigation:** the header SHALL show an "Analytics" link only while the session status reports the analytics capability.
- The page MUST NOT render a chart library or receive push updates.

#### Scenario: Open the dashboard as a premium user

- **WHEN** a premium user follows the header link
- **THEN** the dashboard loads, announces today's snapshot status, and shows the history, movement, and concentration tables

#### Scenario: Open the dashboard for the first time today

- **WHEN** a premium user whose latest snapshot is from yesterday opens the dashboard
- **THEN** today's snapshot status reads "Captured now"

#### Scenario: Open the dashboard as a free user

- **WHEN** a free-tier user navigates directly to `/analytics`
- **THEN** no dashboard request is sent, the browser is at `/cards`, and the denial message is announced

#### Scenario: Lose the capability while signed in

- **WHEN** a user's tier is changed to free and the cached session status still reports the capability
- **THEN** the dashboard's `403` invalidates the session status, the browser is at `/cards`, and the denial message is announced

#### Scenario: Show a single-snapshot dashboard

- **WHEN** a premium user with one snapshot opens the dashboard
- **THEN** the movers and losers tables show their empty messages and the page passes the accessibility matrix

### Requirement: Analytics Entry And Product Instrumentation Experience

The collection index SHALL show a "Premium analytics" panel with the reference application's copy: an "Open analytics" link for a user whose session status reports the analytics capability, and a non-interactive "Locked for this account" label otherwise. The Vue application SHALL submit product events, fire and forget, at the moments the reference application records them:

- entering the collection index (`value_surface_engaged`, `collection_overview`), choosing the highest-value sort (`highest_value_sort` with sort `value_desc`), and choosing an add-context tile (`collection_add_context_selected` on `collection_index`);
- entering a card's detail page (`value_surface_engaged`, `card_detail`, with the card identifier);
- a successful create from the card form (`collection_card_created` on `card_form`) or from the catalog detail add-print dialog (`collection_card_created` on `catalog_show`), and a successful edit (`repeat_maintenance_saved` on `card_form`), each with the response's group copy count as the quantity and the page's normalized acquisition context when its URL carries one;
- changing the catalog add context to a known value (`collection_add_context_selected` on `catalog_index` from `catalog_index`) and selecting a pack set (`pack_set_selected` with its set code).

The device class SHALL be `mobile` below 640 CSS pixels, `tablet` below 1024, `desktop` otherwise, and `unknown` when no width is available. A failed event submission MUST NOT block, change, or announce anything on the page, and MUST NOT be retried or stored in the browser. Query-string changes on the same route MUST NOT resubmit an entry event.

#### Scenario: Show the panel to an entitled user

- **WHEN** a premium user opens `/cards`
- **THEN** the panel shows the entitled copy and an "Open analytics" link

#### Scenario: Show the panel to a free user

- **WHEN** a free-tier user opens `/cards`
- **THEN** the panel shows the locked copy and "Locked for this account" with no link to `/analytics`

#### Scenario: Submit events at the reference moments

- **WHEN** a user opens `/cards`, sorts by highest value, and creates a card from the card form on a 700-pixel-wide viewport
- **THEN** a request spy records `value_surface_engaged` twice and `collection_card_created` once, each with device class `tablet`

#### Scenario: Survive a failed event submission

- **WHEN** the events route answers `503`
- **THEN** the page behaves and announces exactly as it does when the route answers `204`

### Requirement: Administrator Product Access And Usage Experience

The admin console SHALL add a product-access section and a usage section, each loading through its own request with its own loading and degraded states, inside the `admin` route group.

- **Product access:** the section SHALL provide an email lookup, an empty state, a subject summary showing tier, capabilities, and administrator status, and an update form with "Product tier" (Free or Premium) and "Internal admin" (Standard user or Internal admin) selects, with the reference application's labels and copy. Validation and not-found errors SHALL appear beside their fields and be announced.
- **Self-demotion:** when an update reports that the actor removed their own administrator status, the console MUST announce "Updated product access for {email}. Your admin access was removed, so the admin console is closing.", invalidate the session status, and redirect to `/`.
- **Usage:** the section SHALL show the product-event and analytics-snapshot sources with status badges, the merged recent-activity feed, and the waiting and abandoned snapshot retries. A source reporting `error` MUST be named as degraded and MUST NOT be shown as zero activity.
- The sections MUST pass the accessibility matrix in light, dark, and system color schemes for results, empty, degraded, and validation states, and MUST NOT receive push updates.

#### Scenario: Change a tier from the console

- **WHEN** an administrator looks up a free-tier user and saves the Premium tier
- **THEN** the subject summary shows Premium with the analytics capability, and that user's next visit to `/analytics` loads the dashboard

#### Scenario: Close the console after self-demotion

- **WHEN** an administrator removes their own administrator status while another administrator exists
- **THEN** the self-demotion message is announced and the browser is at `/` without the console

#### Scenario: Show a degraded usage source

- **WHEN** the usage response reports the product-event source as `error`
- **THEN** the usage section names product events as degraded and still shows the snapshot source and retry counts

## MODIFIED Requirements

### Requirement: Bounded Frontend Payload And Browser Storage

The production frontend build SHALL keep initial JavaScript at or below 250 KiB gzip, the lazy catalog route group at or below 150 KiB gzip, the lazy accounts route group at or below 60 KiB gzip, the lazy `admin` route group at or below 60 KiB gzip, the lazy `collection` route group at or below 60 KiB gzip, the lazy `decks` route group at or below 120 KiB gzip, the lazy `playtest` route group at or below 80 KiB gzip, and the lazy `analytics` route group at or below 60 KiB gzip, excluding images. The browser application MUST NOT place tokens, passwords, client secrets, or session material in Local Storage, Session Storage, IndexedDB, or URLs, and MUST NOT place a playtest session handle in Local Storage, IndexedDB, or URLs. The only permitted persistent browser-storage entry is the Local Storage theme preference `grimoire:theme`, holding `light` or `dark`; system mode removes it. The only permitted Session Storage entry is `grimoire:playtest`, holding JSON with exactly a deck identifier and a playtest session handle; the handle is an owner-bound lookup key, not a credential or session material.

#### Scenario: Check release bundle budgets

- **WHEN** the production bundle report is evaluated in validation
- **THEN** initial, catalog, accounts, admin, collection, decks, playtest, and analytics JavaScript remain within their gzip budgets, and every emitted deck and playtest chunk belongs to a budgeted group

#### Scenario: Inspect browser storage

- **WHEN** any release browser test completes
- **THEN** Local Storage holds at most the `grimoire:theme` entry with a permitted value, Session Storage holds at most the `grimoire:playtest` entry with exactly a deck identifier and a session handle, IndexedDB is empty, storage and the current URL contain no identity secret or token material, and the URL contains no playtest session handle
