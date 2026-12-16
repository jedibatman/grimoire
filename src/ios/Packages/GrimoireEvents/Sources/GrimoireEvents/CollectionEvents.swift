// This change's events: the `ios-application` requirement "Collection Usage Events" (design,
// Decision 18 and Event Table). Each struct's `// payload:` comment is its Payload cell in the
// table grammar of Decision 9; scripts/ios/event-contract.test.mjs checks it against the specs
// and CollectionEventsTests checks it against the struct. No payload holds a name, query, set
// code, note, or id. Several events nest a token enum of the same name (`Source`, `Scope`),
// so each token property names its enum with its event (`CopyAdded.Source`): the contract
// check finds a token's values through the property's declared type.

/// Results for a settled search text or filter change are shown, once per settled result.
public struct CatalogSearched: UsageEvent {
    // payload: `surface` token: `search`, `quick_add`; `result_count` int; `query_length` int; `filter_count` int; `substring_matches` int; `duration_ms` int
    public static let name: EventName = "catalog_search"
    public enum Surface: String, EventToken { case search, quickAdd = "quick_add" }
    public var surface: CatalogSearched.Surface
    public var resultCount: Int
    public var queryLength: Int
    public var filterCount: Int
    public var substringMatches: Int
    public var durationMs: Int

    public init(surface: Surface, resultCount: Int, queryLength: Int, filterCount: Int, substringMatches: Int, durationMs: Int) {
        self.surface = surface
        self.resultCount = resultCount
        self.queryLength = queryLength
        self.filterCount = filterCount
        self.substringMatches = substringMatches
        self.durationMs = durationMs
    }

    public var payload: EventPayload {
        var payload = EventPayload()
        payload.set("surface", surface)
        payload.set("result_count", resultCount)
        payload.set("query_length", queryLength)
        payload.set("filter_count", filterCount)
        payload.set("substring_matches", substringMatches)
        payload.set("duration_ms", durationMs)
        return payload
    }
}

/// Card detail opens.
public struct CardViewed: UsageEvent {
    // payload: `source` token: `search`, `collection`, `quick_add`, `scan`; `print_count` int; `online` bool
    public static let name: EventName = "card_viewed"
    public enum Source: String, EventToken { case search, collection, quickAdd = "quick_add", scan }
    public var source: CardViewed.Source
    public var printCount: Int
    public var online: Bool

    public init(source: Source, printCount: Int, online: Bool) {
        self.source = source
        self.printCount = printCount
        self.online = online
    }

    public var payload: EventPayload {
        var payload = EventPayload()
        payload.set("source", source)
        payload.set("print_count", printCount)
        payload.set("online", online)
        return payload
    }
}

/// An add commits. A multi-identity `addBatch` is recorded once, with the total `count`, the
/// first identity's finish and condition, and `finishFellBack` false.
public struct CopyAdded: UsageEvent {
    // payload: `source` token: `search`, `quick_add`, `collection`, `scan`, `import`; `count` int; `finish` token: `nonfoil`, `foil`, `etched`; `condition` token: `mint`, `near_mint`, `light_played`, `moderately_played`, `heavily_played`, `damaged`; `finish_fell_back` bool
    public static let name: EventName = "copy_added"
    public enum Source: String, EventToken { case search, quickAdd = "quick_add", collection, scan, imported = "import" }
    public enum Finish: String, EventToken { case nonfoil, foil, etched }
    public enum Condition: String, EventToken {
        case mint, nearMint = "near_mint", lightPlayed = "light_played", moderatelyPlayed = "moderately_played"
        case heavilyPlayed = "heavily_played", damaged
    }
    public var source: CopyAdded.Source
    public var count: Int
    public var finish: CopyAdded.Finish
    public var condition: CopyAdded.Condition
    public var finishFellBack: Bool

    public init(source: Source, count: Int, finish: Finish, condition: Condition, finishFellBack: Bool) {
        self.source = source
        self.count = count
        self.finish = finish
        self.condition = condition
        self.finishFellBack = finishFellBack
    }

    public var payload: EventPayload {
        var payload = EventPayload()
        payload.set("source", source)
        payload.set("count", count)
        payload.set("finish", finish)
        payload.set("condition", condition)
        payload.set("finish_fell_back", finishFellBack)
        return payload
    }
}

/// A group or copy edit commits. Eight keys, the most a payload may hold.
public struct CopyEdited: UsageEvent {
    // payload: `scope` token: `group`, `copy`; `source` token: `collection`, `scan`; `copy_count` int; `quantity_delta` int; `print_changed` bool; `finish_changed` bool; `condition_changed` bool; `notes_changed` bool
    public static let name: EventName = "copy_edited"
    public enum Scope: String, EventToken { case group, copy }
    public enum Source: String, EventToken { case collection, scan }
    public var scope: CopyEdited.Scope
    public var source: CopyEdited.Source
    public var copyCount: Int
    public var quantityDelta: Int
    public var printChanged: Bool
    public var finishChanged: Bool
    public var conditionChanged: Bool
    public var notesChanged: Bool

    public init(
        scope: Scope, source: Source, copyCount: Int, quantityDelta: Int, printChanged: Bool, finishChanged: Bool,
        conditionChanged: Bool, notesChanged: Bool
    ) {
        self.scope = scope
        self.source = source
        self.copyCount = copyCount
        self.quantityDelta = quantityDelta
        self.printChanged = printChanged
        self.finishChanged = finishChanged
        self.conditionChanged = conditionChanged
        self.notesChanged = notesChanged
    }

    public var payload: EventPayload {
        var payload = EventPayload()
        payload.set("scope", scope)
        payload.set("source", source)
        payload.set("copy_count", copyCount)
        payload.set("quantity_delta", quantityDelta)
        payload.set("print_changed", printChanged)
        payload.set("finish_changed", finishChanged)
        payload.set("condition_changed", conditionChanged)
        payload.set("notes_changed", notesChanged)
        return payload
    }
}

/// A group or copy delete commits.
public struct CopyDeleted: UsageEvent {
    // payload: `scope` token: `group`, `copy`; `source` token: `collection`, `scan`; `copy_count` int
    public static let name: EventName = "copy_deleted"
    public enum Scope: String, EventToken { case group, copy }
    public enum Source: String, EventToken { case collection, scan }
    public var scope: CopyDeleted.Scope
    public var source: CopyDeleted.Source
    public var copyCount: Int

    public init(scope: Scope, source: Source, copyCount: Int) {
        self.scope = scope
        self.source = source
        self.copyCount = copyCount
    }

    public var payload: EventPayload {
        var payload = EventPayload()
        payload.set("scope", scope)
        payload.set("source", source)
        payload.set("copy_count", copyCount)
        return payload
    }
}

/// An Undo answers.
public struct Undo: UsageEvent {
    // payload: `source` token: `search`, `quick_add`, `collection`, `scan`; `removed` int; `changed` int; `missing` int
    public static let name: EventName = "undo"
    public enum Source: String, EventToken { case search, quickAdd = "quick_add", collection, scan }
    public var source: Undo.Source
    public var removed: Int
    public var changed: Int
    public var missing: Int

    public init(source: Source, removed: Int, changed: Int, missing: Int) {
        self.source = source
        self.removed = removed
        self.changed = changed
        self.missing = missing
    }

    public var payload: EventPayload {
        var payload = EventPayload()
        payload.set("source", source)
        payload.set("removed", removed)
        payload.set("changed", changed)
        payload.set("missing", missing)
        return payload
    }
}

/// The collection's sort or filters change, or its search settles, once per settled result.
public struct CollectionViewChanged: UsageEvent {
    // payload: `sort` token: `name`, `value`, `recent`; `filter_count` int; `searching` bool; `group_count` int
    public static let name: EventName = "collection_view_changed"
    public enum Sort: String, EventToken { case name, value, recent }
    public var sort: CollectionViewChanged.Sort
    public var filterCount: Int
    public var searching: Bool
    public var groupCount: Int

    public init(sort: Sort, filterCount: Int, searching: Bool, groupCount: Int) {
        self.sort = sort
        self.filterCount = filterCount
        self.searching = searching
        self.groupCount = groupCount
    }

    public var payload: EventPayload {
        var payload = EventPayload()
        payload.set("sort", sort)
        payload.set("filter_count", filterCount)
        payload.set("searching", searching)
        payload.set("group_count", groupCount)
        return payload
    }
}

/// A refresh run ends.
public struct RefreshDone: UsageEvent {
    // payload: `trigger` token: `schedule`, `manual`, `view`; `outcome` token: `completed`, `offline`, `rate_limited`, `failed`, `interrupted`; `requested` int; `updated` int; `not_found` int; `batches` int; `duration_ms` int
    public static let name: EventName = "refresh_done"
    public enum Trigger: String, EventToken { case schedule, manual, view }
    public enum Outcome: String, EventToken { case completed, offline, rateLimited = "rate_limited", failed, interrupted }
    public var trigger: RefreshDone.Trigger
    public var outcome: RefreshDone.Outcome
    public var requested: Int
    public var updated: Int
    public var notFound: Int
    public var batches: Int
    public var durationMs: Int

    public init(trigger: Trigger, outcome: Outcome, requested: Int, updated: Int, notFound: Int, batches: Int, durationMs: Int) {
        self.trigger = trigger
        self.outcome = outcome
        self.requested = requested
        self.updated = updated
        self.notFound = notFound
        self.batches = batches
        self.durationMs = durationMs
    }

    public var payload: EventPayload {
        var payload = EventPayload()
        payload.set("trigger", trigger)
        payload.set("outcome", outcome)
        payload.set("requested", requested)
        payload.set("updated", updated)
        payload.set("not_found", notFound)
        payload.set("batches", batches)
        payload.set("duration_ms", durationMs)
        return payload
    }
}

/// The reader clears the image cache.
public struct ImageCacheCleared: UsageEvent {
    // payload: `removed_mb` int
    public static let name: EventName = "image_cache_cleared"
    public var removedMb: Int

    public init(removedMb: Int) {
        self.removedMb = removedMb
    }

    public var payload: EventPayload {
        var payload = EventPayload()
        payload.set("removed_mb", removedMb)
        return payload
    }
}
