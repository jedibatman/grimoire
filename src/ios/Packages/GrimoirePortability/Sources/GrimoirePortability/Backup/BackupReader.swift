// Reads a backup file's bytes into a document (change add-collection-backup-format's design,
// "Format Version 1"): the file-level checks 1 to 9 in order, then each row's normalized copy
// or its first error. It knows no clock, catalog, collection, or account.
import Foundation
import GrimoireData

public enum BackupReader {
    private static let copiesPerReport = 500

    public static func read(_ data: Data) -> BackupDocument { read(data) { _, _ in } }

    /// Also reports the copies done and their number, at 0 and then every 500, once the file's
    /// own checks have passed.
    static func read(_ data: Data, progress: (_ done: Int, _ total: Int) -> Void) -> BackupDocument {
        guard data.count <= BackupFormat.maxFileBytes else { return refused(.fileTooLarge) }
        let json: StrictJSONDocument
        do {
            json = try StrictJSONReader.read(data, keepingCopies: BackupFormat.maxCopies)
        } catch {
            switch error {
            case .invalidEncoding: return refused(.invalidEncoding)
            case .malformed: return refused(.malformedJSON)
            }
        }
        guard let members = json.members, case .text(let format)? = members["format"],
              PortabilityText.isSame(format, BackupFormat.formatName)
        else { return refused(.unsupportedFormat) }

        if let issue = versionIssue(members["version"]) { return refused(issue, copiesRead: json.copyCount) }
        guard case .text(let exportedAt)? = members["exported_at"], Timestamp.date(from: exportedAt) != nil,
              case .text(let source)? = members["source"], isSource(source),
              let account = account(members["account"]), let copies = json.copies
        else { return refused(.invalidDocument, copiesRead: json.copyCount) }

        let header = BackupHeader(
            version: BackupFormat.version, exportedAt: exportedAt, source: source, account: account, copyCount: json.copyCount)
        guard json.copyCount <= BackupFormat.maxCopies else {
            return refused(.tooManyCopies, header: header, copiesRead: json.copyCount)
        }
        let rows = copies.enumerated().map { index, raw in
            if index.isMultiple(of: copiesPerReport) { progress(index, copies.count) }
            return row(raw, at: index)
        }
        if let id = firstSharedID(rows) {
            return refused(.duplicateCopyID, details: ["copyId": CopyID.text(id)], header: header, copiesRead: json.copyCount)
        }
        return BackupDocument(header: header, fileIssue: nil, fileIssueDetails: [:], copiesRead: json.copyCount, rows: rows)
    }

    private static func refused(
        _ issue: BackupFileIssue, details: [String: String] = [:], header: BackupHeader? = nil, copiesRead: Int = 0
    ) -> BackupDocument {
        BackupDocument(header: header, fileIssue: issue, fileIssueDetails: details, copiesRead: copiesRead, rows: [])
    }

    // The header

    /// Judges the number as it is written: `1` is supported, any larger run of digits is newer,
    /// and everything else, `1.0` and `1e1` included, is unsupported. JSON allows no leading zero.
    private static func versionIssue(_ value: JSONMemberValue?) -> BackupFileIssue? {
        guard case .number(let token)? = value, token.utf8.allSatisfy({ UInt8(ascii: "0")...UInt8(ascii: "9") ~= $0 }), token != "0"
        else { return .unsupportedVersion }
        return token == String(BackupFormat.version) ? nil : .newerVersion
    }

    private static func isSource(_ text: String) -> Bool {
        1...BackupFormat.maxSourceLength ~= text.utf8.count && text.utf8.allSatisfy { byte in
            switch byte {
            case UInt8(ascii: "a")...UInt8(ascii: "z"), UInt8(ascii: "0")...UInt8(ascii: "9"), UInt8(ascii: "-"): true
            default: false
            }
        }
    }

    /// The account marker; `.some(nil)` when the file names none, nil when the member is invalid.
    private static func account(_ value: JSONMemberValue?) -> UUID?? {
        switch value {
        case nil, .null: .some(nil)
        default: id(value).map { .some($0) }
        }
    }

    // Rows

    /// The id of the first row, in file order, whose id another row has too.
    private static func firstSharedID(_ rows: [BackupReadRow]) -> UUID? {
        var firstRows: [UUID: Int] = Dictionary(minimumCapacity: rows.count)
        var shared: Int?
        for (index, row) in rows.enumerated() {
            guard let id = row.copyID else { continue }
            if let first = firstRows[id] {
                shared = min(first, shared ?? first)
            } else {
                firstRows[id] = index
            }
        }
        return shared.flatMap { rows[$0].copyID }
    }

    private static func row(_ raw: RawCopy, at index: Int) -> BackupReadRow {
        guard let members = raw.members else { return BackupReadRow(index: index, copyID: nil, copy: nil, error: .invalidCopy) }
        guard let id = id(members["id"]) else { return BackupReadRow(index: index, copyID: nil, copy: nil, error: .invalidID) }
        func failed(_ error: BackupRowError) -> BackupReadRow { BackupReadRow(index: index, copyID: id, copy: nil, error: error) }

        guard let game = token(members["game"], of: BackupFormat.games, \.self) else { return failed(.invalidGame) }
        guard let optionalName = optionalText(members["name"]), let name = optionalName else { return failed(.invalidName) }
        guard let setCode = optionalText(members["set_code"], normalizedBy: TextCase.upper) else { return failed(.invalidSetCode) }
        guard let collectorNumber = optionalText(members["collector_number"]) else { return failed(.invalidCollectorNumber) }
        guard let printText = optionalText(members["catalog_print_id"]) else { return failed(.invalidPrintID) }
        let printID = printText.flatMap(CopyID.parse)
        if printText != nil, printID == nil { return failed(.invalidPrintID) }
        if printID != nil, game != BackupFormat.printGame { return failed(.printGameMismatch) }
        guard let finish = token(members["finish"], of: Finish.allCases, \.rawValue) else { return failed(.invalidFinish) }
        guard let condition = token(members["condition"], of: Condition.allCases, \.rawValue) else { return failed(.invalidCondition) }
        guard let notes = optionalText(members["notes"]) else { return failed(.invalidNotes) }
        guard let insertedAt = timestamp(members["inserted_at"]), let updatedAt = timestamp(members["updated_at"]), insertedAt <= updatedAt
        else { return failed(.invalidTimestamp) }

        return BackupReadRow(
            index: index, copyID: id,
            copy: Copy(
                id: id, game: game, name: name, setCode: setCode, collectorNumber: collectorNumber, catalogPrintID: printID,
                finish: finish, condition: condition, notes: notes, insertedAt: insertedAt, updatedAt: updatedAt),
            error: nil)
    }

    /// A copy id or account marker: a hyphenated UUID, untrimmed, and not the nil one.
    private static func id(_ value: JSONMemberValue?) -> UUID? {
        guard case .text(let text)? = value, let id = CopyID.parse(text), id != UUID(uuid: UUID_NULL) else { return nil }
        return id
    }

    /// The one of `values` whose text is exactly the member's.
    private static func token<Value>(_ value: JSONMemberValue?, of values: [Value], _ text: (Value) -> String) -> Value? {
        guard case .text(let read)? = value else { return nil }
        return values.first { PortabilityText.isSame(text($0), read) }
    }

    /// A text member, trimmed and normalized; `.some(nil)` when it is absent, null, or blank,
    /// and nil when it is not text the format allows.
    private static func optionalText(_ value: JSONMemberValue?, normalizedBy normalize: (String) -> String = { $0 }) -> String?? {
        switch value {
        case nil, .null: return .some(nil)
        case .text(let read)?:
            let text = normalize(PortabilityText.trimmed(read))
            if text.isEmpty { return .some(nil) }
            return PortabilityText.codePointCount(text) <= BackupFormat.maxTextCodePoints ? .some(text) : nil
        default: return nil
        }
    }

    private static func timestamp(_ value: JSONMemberValue?) -> Date? {
        guard case .text(let text)? = value else { return nil }
        return Timestamp.date(from: text)
    }
}
