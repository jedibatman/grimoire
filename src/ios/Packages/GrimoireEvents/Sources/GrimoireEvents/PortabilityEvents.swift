// The export and import events: the `ios-application` requirement "Portability Usage Events".
// Each struct's `// payload:` comment is its Payload cell; scripts/ios/event-contract.test.mjs
// checks it against the specs and PortabilityEventsTests checks it against the struct. No
// payload holds a card name, note, file name, or id. An export records `ExportDone`, and a
// ManaBox import also records `CopyAdded`.

/// The kind of file an import reads.
public enum ImportKind: String, EventToken { case backup, manaBoxCSV = "manabox_csv" }

/// What an import does with the collection. A ManaBox import always adds.
public enum ImportMode: String, EventToken { case merge, replace, add }

/// A backup or ManaBox preview is shown, including after a mode change or a stale apply.
public struct ImportPreviewed: UsageEvent {
    // payload: `kind` token: `backup`, `manabox_csv`; `mode` token: `merge`, `replace`, `add`; `complete` bool; `item_count` int; `file_issue` token: `none`, `file_too_large`, `invalid_encoding`, `malformed_json`, `unsupported_format`, `newer_version`, `unsupported_version`, `invalid_document`, `too_many_copies`, `duplicate_copy_id`, `no_importable_copies`, `row_errors_block_replace`, `malformed_csv`, `unsupported_csv_header`, `too_many_rows`, `empty_import`, `import_too_large`, `no_importable_rows`
    public static let name: EventName = "import_previewed"
    /// The problem with the whole file: a backup's or a ManaBox file's codes, or `none`.
    public enum FileIssue: String, EventToken {
        case noIssue = "none"
        case fileTooLarge = "file_too_large"
        case invalidEncoding = "invalid_encoding"
        case malformedJSON = "malformed_json"
        case unsupportedFormat = "unsupported_format"
        case newerVersion = "newer_version"
        case unsupportedVersion = "unsupported_version"
        case invalidDocument = "invalid_document"
        case tooManyCopies = "too_many_copies"
        case duplicateCopyID = "duplicate_copy_id"
        case noImportableCopies = "no_importable_copies"
        case rowErrorsBlockReplace = "row_errors_block_replace"
        case malformedCSV = "malformed_csv"
        case unsupportedCSVHeader = "unsupported_csv_header"
        case tooManyRows = "too_many_rows"
        case emptyImport = "empty_import"
        case importTooLarge = "import_too_large"
        case noImportableRows = "no_importable_rows"
    }
    public var kind: ImportKind
    public var mode: ImportMode
    public var complete: Bool
    /// Copies read for a backup, rows read for a ManaBox file.
    public var itemCount: Int
    public var fileIssue: ImportPreviewed.FileIssue

    public init(kind: ImportKind, mode: ImportMode, complete: Bool, itemCount: Int, fileIssue: FileIssue) {
        self.kind = kind
        self.mode = mode
        self.complete = complete
        self.itemCount = itemCount
        self.fileIssue = fileIssue
    }

    public var payload: EventPayload {
        var payload = EventPayload()
        payload.set("kind", kind)
        payload.set("mode", mode)
        payload.set("complete", complete)
        payload.set("item_count", itemCount)
        payload.set("file_issue", fileIssue)
        return payload
    }
}

/// An import's apply commits. Eight keys, the most a payload may hold.
public struct ImportDone: UsageEvent {
    // payload: `kind` token: `backup`, `manabox_csv`; `mode` token: `merge`, `replace`, `add`; `created_count` int; `updated_count` int; `deleted_count` int; `skipped_count` int; `safety_backup` bool; `elapsed_ms` int
    public static let name: EventName = "import_done"
    public var kind: ImportKind
    public var mode: ImportMode
    public var createdCount: Int
    public var updatedCount: Int
    public var deletedCount: Int
    public var skippedCount: Int
    public var safetyBackup: Bool
    public var elapsedMs: Int

    public init(
        kind: ImportKind, mode: ImportMode, createdCount: Int, updatedCount: Int, deletedCount: Int, skippedCount: Int,
        safetyBackup: Bool, elapsedMs: Int
    ) {
        self.kind = kind
        self.mode = mode
        self.createdCount = createdCount
        self.updatedCount = updatedCount
        self.deletedCount = deletedCount
        self.skippedCount = skippedCount
        self.safetyBackup = safetyBackup
        self.elapsedMs = elapsedMs
    }

    public var payload: EventPayload {
        var payload = EventPayload()
        payload.set("kind", kind)
        payload.set("mode", mode)
        payload.set("created_count", createdCount)
        payload.set("updated_count", updatedCount)
        payload.set("deleted_count", deletedCount)
        payload.set("skipped_count", skippedCount)
        payload.set("safety_backup", safetyBackup)
        payload.set("elapsed_ms", elapsedMs)
        return payload
    }
}

/// An apply finds the collection or catalog changed since its preview and writes nothing.
public struct ImportStale: UsageEvent {
    // payload: `kind` token: `backup`, `manabox_csv`; `mode` token: `merge`, `replace`, `add`
    public static let name: EventName = "import_stale"
    public var kind: ImportKind
    public var mode: ImportMode

    public init(kind: ImportKind, mode: ImportMode) {
        self.kind = kind
        self.mode = mode
    }

    public var payload: EventPayload {
        var payload = EventPayload()
        payload.set("kind", kind)
        payload.set("mode", mode)
        return payload
    }
}

/// The reader closes a preview without importing.
public struct ImportCancelled: UsageEvent {
    // payload: `kind` token: `backup`, `manabox_csv`; `mode` token: `merge`, `replace`, `add`; `complete` bool
    public static let name: EventName = "import_cancelled"
    public var kind: ImportKind
    public var mode: ImportMode
    public var complete: Bool

    public init(kind: ImportKind, mode: ImportMode, complete: Bool) {
        self.kind = kind
        self.mode = mode
        self.complete = complete
    }

    public var payload: EventPayload {
        var payload = EventPayload()
        payload.set("kind", kind)
        payload.set("mode", mode)
        payload.set("complete", complete)
        return payload
    }
}

/// An apply's safety backup or write fails and nothing is written, unless the database's
/// commit itself failed.
public struct ImportFailed: UsageEvent {
    // payload: `kind` token: `backup`, `manabox_csv`; `mode` token: `merge`, `replace`, `add`; `stage` token: `safety_backup`, `write`
    public static let name: EventName = "import_failed"
    public enum Stage: String, EventToken { case safetyBackup = "safety_backup", write }
    public var kind: ImportKind
    public var mode: ImportMode
    public var stage: ImportFailed.Stage

    public init(kind: ImportKind, mode: ImportMode, stage: Stage) {
        self.kind = kind
        self.mode = mode
        self.stage = stage
    }

    public var payload: EventPayload {
        var payload = EventPayload()
        payload.set("kind", kind)
        payload.set("mode", mode)
        payload.set("stage", stage)
        return payload
    }
}
