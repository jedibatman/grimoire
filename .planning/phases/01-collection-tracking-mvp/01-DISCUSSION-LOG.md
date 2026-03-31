# Phase 1: Collection Tracking MVP - Discussion Log

> **Audit trail only.** Do not use as input to planning, research, or execution agents.
> Decisions are captured in CONTEXT.md — this log preserves the alternatives considered.

**Date:** 2026-03-31
**Phase:** 1-Collection Tracking MVP
**Areas discussed:** Collection default experience, Add-card and print confirmation flow, Value visibility in the free product, Mobile maintenance loop, Instrumentation and success signals

---

## Collection default experience

| Option | Description | Selected |
|--------|-------------|----------|
| Dense inventory table | Spreadsheet-like scanability, strongest on desktop, weakest on mobile | |
| Hybrid summary + compact rows | Summary cards first, then compact holdings list | ✓ |
| Card stack / gallery first | Visual and phone-friendly, but weaker for large-collection scanning | |
| You decide | Defer the product default to the agent | |

**User's choice:** Hybrid summary + compact rows
**Notes:** Summary should show value + copy count + unique cards. Rows should balance identity and estimated value. Default ordering should be name / identity first.

---

## Add-card and print confirmation flow

| Option | Description | Selected |
|--------|-------------|----------|
| Always from print detail | Safest, print-confirmed add path | |
| Usually from concept detail, with print picker inline | Faster, but adds complexity to concept detail | |
| Directly from search results when possible | Fastest, weakest for trust and print certainty | |
| Hybrid safety path | Print detail is the default, but concept detail may add the currently shown print directly when that print is already obviously the intended one | ✓ |

**User's choice:** Hybrid safety path
**Notes:** Add should still go through the collection form every time. Search should remain concept-first with shortcuts only when the current print is obvious. Changing the selected print during add should restart the flow against the new print.

---

## Value visibility in the free product

| Option | Description | Selected |
|--------|-------------|----------|
| Supportive | Value is visible but secondary to collection truth | |
| Primary-but-not-analytical | Value is a main return reason, but still framed as “worth now” | ✓ |
| Aggressively front-and-center | Makes the product feel like an investment dashboard | |
| You decide | Defer the product default to the agent | |

**User's choice:** Primary-but-not-analytical
**Notes:** Collection-level value should appear on the collection home with selective repetition elsewhere. Missing pricing should be explicit but calm. Free Phase 1 should stop at total value plus lightweight per-card value visibility.

---

## Mobile maintenance loop

| Option | Description | Selected |
|--------|-------------|----------|
| Quick add after acquisition | Optimize mobile for capture immediately after buying, trading, or opening cards | ✓ |
| Collection browsing | Optimize for passive browsing on a phone | |
| Editing and correcting existing entries | Optimize for correction rather than acquisition | |
| You decide | Defer the product default to the agent | |

**User's choice:** Quick add after acquisition
**Notes:** Mobile collection home should stay summary-first. Add flow should be guided and short. Phase 1 should expose explicit single-card add and pack-add contexts, with pack add narrowing search scope and staying lightweight.

---

## Instrumentation and success signals

| Option | Description | Selected |
|--------|-------------|----------|
| Users create large collections | Size as the main success signal | |
| Users come back to maintain the collection after acquisitions | Repeat maintenance as the main habit signal | ✓ |
| Users spend a lot of time browsing | Time-in-app as the main signal | |
| You decide | Defer the product default to the agent | |

**User's choice:** Repeat maintenance after acquisitions
**Notes:** Strong supporting signal is revisiting owned-card value surfaces. Instrumentation should stay internal-only. Minimum segmentation should cover acquisition context, device, and value intent while keeping the model simple.

## the agent's Discretion

- Exact summary-card visual design
- Secondary sort/filter affordances for value-oriented inspection
- Event naming and schema details

## Deferred Ideas

None.
