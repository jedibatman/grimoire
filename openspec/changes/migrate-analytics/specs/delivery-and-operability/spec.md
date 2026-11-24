## ADDED Requirements

### Requirement: Analytics Diagnostics

The application SHALL emit structured analytics diagnostics in a reserved event block. The analytics shape step SHALL log whether it created, verified, or refused the tables, naming a refusal's object class. Each snapshot capture SHALL log its source, outcome, snapshot date, group count, and elapsed time, and a failed capture SHALL log its stage (`lock`, `read`, `collection-unavailable`, `write`, or `cancelled`). The retry job SHALL log enqueue, enqueue failure, expiry, and a missing user. A dashboard load SHALL log its snapshot status and history length, or its failure stage. An accepted product event SHALL log only its event name, surface, device class, acquisition context, and value intent; a refused event SHALL log only the failing field keys. A product-access update SHALL log the actor's and the affected user's internal identifiers, the resulting tier and administrator status, and the outcome. A usage source failure or timeout SHALL log the source name. The `grant-analytics` command SHALL log its outcome with the internal identifier when one exists.

Analytics diagnostics MUST NOT contain emails, card names, set codes, collector numbers, notes, card, print, or owner identifiers other than the product-access identifiers above, monetary amounts, product-event metadata values, request bodies, or connection details.

#### Scenario: Log a deduplicated capture

- **WHEN** a capture refreshes an existing snapshot for today
- **THEN** one event records the source, outcome `deduplicated`, snapshot date, group count, and elapsed time, without any owner identifier, card content, or amount

#### Scenario: Log a refused product event

- **WHEN** a product event is refused for its `surface` and `setCode`
- **THEN** the event names the field keys `surface` and `setCode` and no submitted value

#### Scenario: Log a product-access update

- **WHEN** an administrator changes a user's tier
- **THEN** the event records both internal identifiers, the resulting tier and administrator status, and the outcome, and no email

#### Scenario: Log an analytics shape refusal

- **WHEN** the analytics shape step refuses a mismatched table
- **THEN** the event names the differing object class and no row data
