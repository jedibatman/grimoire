// The Import And Export screen's model. So far only the file issue an `import_previewed` event
// carries.
import GrimoireEvents
import GrimoirePortability

// No `default`: a new file-level code must get its own token to compile.
extension ImportPreviewed.FileIssue {
    /// The token for a backup's file issue; `noIssue` only for nil.
    init(_ issue: BackupFileIssue?) {
        self = switch issue {
        case nil: .noIssue
        case .fileTooLarge: .fileTooLarge
        case .invalidEncoding: .invalidEncoding
        case .malformedJSON: .malformedJSON
        case .unsupportedFormat: .unsupportedFormat
        case .newerVersion: .newerVersion
        case .unsupportedVersion: .unsupportedVersion
        case .invalidDocument: .invalidDocument
        case .tooManyCopies: .tooManyCopies
        case .duplicateCopyID: .duplicateCopyID
        case .noImportableCopies: .noImportableCopies
        case .rowErrorsBlockReplace: .rowErrorsBlockReplace
        }
    }

    /// The token for a ManaBox file's file issue; `noIssue` only for nil.
    init(_ issue: ManaBoxFileIssue?) {
        self = switch issue {
        case nil: .noIssue
        case .fileTooLarge: .fileTooLarge
        case .invalidEncoding: .invalidEncoding
        case .malformedCSV: .malformedCSV
        case .unsupportedCSVHeader: .unsupportedCSVHeader
        case .tooManyRows: .tooManyRows
        case .emptyImport: .emptyImport
        case .importTooLarge: .importTooLarge
        case .noImportableRows: .noImportableRows
        }
    }
}
