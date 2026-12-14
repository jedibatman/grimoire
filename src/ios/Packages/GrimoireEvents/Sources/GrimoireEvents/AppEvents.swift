// This change's events: the `ios-application` requirement "App Usage Events" (design,
// Initial Event Table). Each struct's `// payload:` comment is its Payload cell in the table
// grammar of Decision 9; scripts/ios/event-contract.test.mjs checks it against the specs and
// AppEventsTests checks it against the struct. Later changes add their events in their own
// files, each with its own spec table.

/// The app becomes active.
public struct AppOpened: UsageEvent {
    // payload: `cold_start` bool; `new_session` bool
    public static let name: EventName = "app_opened"
    public var coldStart: Bool
    public var newSession: Bool

    public init(coldStart: Bool, newSession: Bool) {
        self.coldStart = coldStart
        self.newSession = newSession
    }

    public var payload: EventPayload {
        var payload = EventPayload()
        payload.set("cold_start", coldStart)
        payload.set("new_session", newSession)
        return payload
    }
}

/// The reader selects a tab; not the tab restored at launch.
public struct TabSelected: UsageEvent {
    // payload: `tab` token: `collection`, `search`, `scan`, `settings`
    public static let name: EventName = "tab_selected"
    public enum Tab: String, EventToken { case collection, search, scan, settings }
    public var tab: Tab

    public init(tab: Tab) {
        self.tab = tab
    }

    public var payload: EventPayload {
        var payload = EventPayload()
        payload.set("tab", tab)
        return payload
    }
}

/// An export file is written and offered to the reader.
public struct ExportDone: UsageEvent {
    // payload: `kind` token: `usage_events`, `backup`, `scan_records`; `item_count` int
    public static let name: EventName = "export_done"
    public enum Kind: String, EventToken { case usageEvents = "usage_events", backup, scanRecords = "scan_records" }
    public var kind: Kind
    public var itemCount: Int

    public init(kind: Kind, itemCount: Int) {
        self.kind = kind
        self.itemCount = itemCount
    }

    public var payload: EventPayload {
        var payload = EventPayload()
        payload.set("kind", kind)
        payload.set("item_count", itemCount)
        return payload
    }
}

/// The reader clears the usage log.
public struct UsageLogCleared: UsageEvent {
    // payload: `removed_count` int
    public static let name: EventName = "usage_log_cleared"
    public var removedCount: Int

    public init(removedCount: Int) {
        self.removedCount = removedCount
    }

    public var payload: EventPayload {
        var payload = EventPayload()
        payload.set("removed_count", removedCount)
        return payload
    }
}

/// A launch opens a catalog whose hash differs from the recorded one.
public struct CatalogUpdated: UsageEvent {
    // payload: `print_count` int; `unresolved_copies` int; `first_install` bool
    public static let name: EventName = "catalog_updated"
    public var printCount: Int
    public var unresolvedCopies: Int
    public var firstInstall: Bool

    public init(printCount: Int, unresolvedCopies: Int, firstInstall: Bool) {
        self.printCount = printCount
        self.unresolvedCopies = unresolvedCopies
        self.firstInstall = firstInstall
    }

    public var payload: EventPayload {
        var payload = EventPayload()
        payload.set("print_count", printCount)
        payload.set("unresolved_copies", unresolvedCopies)
        payload.set("first_install", firstInstall)
        return payload
    }
}
